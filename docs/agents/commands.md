# SimuLean MCP commands

> Generated from the code by `Tools/Docs/command_reference.py` — do not edit by hand (run it after changing a
> command; `--check` fails when this file is not current). How to use them together: [workflow.md](workflow.md);
> what their errors mean: [errors.md](errors.md).

48 commands. Every answer is a JSON object with the command's fields plus `errors` and `warnings` (what was
logged while it ran). Objects are named by their GameObject name (unique) or their hierarchy path. String
arguments that take a list accept the shorthand shown or JSON.

## Describing the model

### `simulean_types`

List the SimuLean element types and tools that can be placed (the Library's entries: by default the Core pack's, each other pack as one line; pack=<name> or pack=all lists them); with 'type', that type's fields (simulean_set), the keys of every distribution, the fields of its lists' items and its catalog keys (simulean_run_headless factors; textFactors: the text settings, varied by texts). Compact by default: the groups every element shares are counted, not listed (detail=full or fields=<group> lists them). One type answers that type's object — over ~40 KB a page at a time (page.next gives the next page's arguments); several (type=A,B) answer {types: [one object per type]}.

| Argument | Type | Default | |
|---|---|---|---|
| `type` | string | — | A Library name, component type or engine type, in any case, with or without spaces / hyphens (e.g. 'Multi-Server', 'MultiServer', 'UnityMultiServer'); several comma-separated ('Queue,Sink'); empty = all. |
| `detail` | string | `"compact"` | Fields shown: compact (default: the type's own fields, shared groups left out unless changed, a distribution as one text) or full (every field); full or fields= also give the inspector's tooltip of each field without a help note, under tips. |
| `fields` | string | — | Only the fields and catalog keys under these paths, comma-separated (e.g. 'processBy,outputStrategy'). |
| `pack` | string | — | Without 'type': the entries listed — empty = the Core pack's (decoration left out) plus one line per other pack; a pack (Core, Continuous, Manufacturing, Intralogistics, Automotive, Healthcare, Shipbuilding, Ports, Roads, Airport), a group (Flow, Presets, Resources, Transport…), a module (Storage, Processors…) or a role (Stations, Templates, Visuals…); all = every entry. |
| `offset` | int | `0` | One type's answer over ~40 KB comes in pages (each field, tip, catalog key… is one part): the first part of a page, from 0; the page's next gives it. A pack listing over the limit too: the first entry listed whole, its next gives it. |

### `simulean_params`

An element's (or tool's) fields with their values — the keys simulean_set writes —, the keys of every distribution, the fields of its lists' items and its catalog keys (the parameters a study varies; textFactors: the text settings, varied by the texts given, with their current text; structural: the catalog keys no study can vary — names, references, tables). Compact by default: the groups every element shares are listed only where changed (detail=full or fields=<group> lists them).

| Argument | Type | Default | |
|---|---|---|---|
| `object` | string | required | The element or tool (GameObject name or hierarchy path). |
| `detail` | string | `"compact"` | Fields shown: compact (default: the type's own fields, shared groups left out unless changed, a distribution as one text) or full (every field); full or fields= also give the inspector's tooltip of each field without a help note, under tips. |
| `fields` | string | — | Only the fields and catalog keys under these paths, comma-separated (e.g. 'processBy,outputStrategy'); a list item whole by its index, 'stations[3]', or one of its fields, 'stations[3].vehicleSocket' (a list's own line cuts its items short). |

### `simulean_model`

The scene's model in one compact answer, as a run builds it: the clock (time unit, horizon, warm-up, end condition, seed), every element (type, next elements in order, parameters under the keys a study varies), the other connections, teams (members, labels, parameters), lists, downtimes, reactions, data tables and the transport network (nodes with their positions and the elements there, tracks with their lengths, the teams on it) — all by name; each team and downtime with its metrics (the study metric path, the statistic names, a downtime's per-target paths downtime:Id@<target> with a team target's members by name); info = the model card (what the model represents, its KPIs, parameters worth varying, assumptions) when the scene has one. section=logic answers instead every decision as one plain sentence (routing, admission, release order, a team's request order and member choice, list queries and orders, waits, reactions; a setting its strategy does not use is left out, a default is marked) with its raw settings, what it reads and writes, and which property writes wake an admission; in Play also its run-time counters (live: items per output and the last choice with the item's labels, entries / refused checks of an admission, wake-ups, releases, requests served, a reaction's fires, a rule's calls). section=layout answers instead where everything stands: a summary line (counts, the model's extent, the floor) and the problems (overlapping footprints, gaps narrower than an aisle, flow running against +X, a flow line crossing an element, objects off the floor or outside the building, floating, decoration inside an element); the rows only when asked (fields=, objects= or detail=full): one per object (type, at [x, z], rotY, footprint [length along its own X, depth along its own Z, height], 3D model, stage along the flow; teams with members and home; a storage's lanes), the transport nodes short, the decoration with detail=full or objects=. section=view (in Play, also paused) answers what the run's views show now: a summary line (the time, items held and drawn, teams) and the problems (items not drawn, outside their element, floating, inside each other, piled above their station; members off their way or inside an element; a load drawn away from its carrier, a train's coupled trailers counted as carried; a part fitted to an item poking out of it); rows with objects= or detail=full (per element its content, items drawn, how high they pile, its view's layout, each item's place, heading, look — model, material, tint, variant —, carrier and fitted parts; per team each member's state, place, way and load); section=layout is refused in Play (the views' own objects carry no mark). section=conveyors answers the conveyors (lanes drawn by their own bed, Transfers): a summary and the problems at their joints (every lane meeting the next one or its Transfer port end to end, within 1 cm and 2°), each with its fix (simulean_connect lays the missing Transfer or closes the joint); rows with objects= or detail=full. An answer over ~40 KB comes a page at a time: page says what it holds, every section's parts and next, the offset of the rest. Read-only.

| Argument | Type | Default | |
|---|---|---|---|
| `object` | string | — | Only this element / team / list / downtime / reaction / table, or the transport network (network, its name; one of its nodes = that node, its tracks and who is there) (empty = the whole model). |
| `parameters` | bool | `true` | Include the parameters (false = the structure only: smaller). |
| `root` | string | — | Model root GameObject (empty = the scene's model). |
| `section` | string | `"model"` | What to answer: model (the default: structure and parameters), logic (the decisions: one sentence each with its settings, what it reads / writes, the admission wake-ups and notes) layout (where each object stands, its footprint and 3D model, and the layout's problems), view (in Play: what the run's views show now and their problems) or conveyors (each conveyor's ends, lengths and shape, and where conveyors meet badly: gaps, overlaps, offsets, height steps, a heading change or a side joint without a Transfer, a lane off its Transfer port, conveyors running through each other, a lane longer or shorter than drawn — each problem with the command that clears it). |
| `detail` | string | `"compact"` | compact (default: empty texts and the scene's automatic points left out, a long or generated list such as a rack's lanes summarised per field) or full (every value; layout: every problem with its kind and severity, every node, the decoration, a storage's lanes). |
| `offset` | int | `0` | The first part of a page of an answer over ~40 KB (from 0; each element, team, list… is one part): the page's next gives it. |
| `objects` | string | — | section=layout: only these objects 'A;B' (names or paths: their rows, decoration, nodes and the building's walls and columns too, network = every transport node; and the problems naming them); section=view: these elements / teams (their rows and problems); section=conveyors: these conveyors (their rows and problems). |
| `fields` | string | — | section=layout: the rows, with these fields 'at,footprint' (type, at, y, rotY, footprint, model, stage, members, home, lanes; all = every field; the name is always given). Without it, objects= or detail=full the answer is the summary and the problems. |
| `problems` | string | — | section=layout / view: only = the summary and every problem, never rows; none = no problems, the rows (every field unless fields=); empty = the problems (the first 30), and the rows when asked. |
| `aisle` | float | `1f` | section=layout: the narrowest clear gap (m) between two elements the flow does not link that is not a problem (1 m: a person with a trolley; 3 for forklifts; 0 = no gap check). |

### `simulean_validate`

Check the scene's model without running it: extract it, build it (each scenario of the optional study: factors / metrics as simulean_run_headless) and resolve the metrics. Answers ok plus the errors and warnings a run would meet (extractor, build, study), with "did you mean"; a choice rule without a Why, or used where the primitive it equals would do, is a warning; objects of the scene whose prefab asset no longer exists or with a missing script are warned by name (and GUID); the clock's levers and scenarios are checked and the model is built with each scenario.

| Argument | Type | Default | |
|---|---|---|---|
| `factors` | string | — | Catalog overrides 'path=v1\|v2;…' or JSON to check too (as simulean_run_headless). |
| `metrics` | string | — | Named metrics 'name=path;…' or JSON to check too. |
| `root` | string | — | Model root GameObject (empty = the scene's model). |
| `scenarios` | string | — | Explicit scenarios instead of factors (JSON): [{"name": "A", "Buf.capacity": 2, "replications": 5}, ...] - every scenario gives every factor. |
| `where` | string | — | Keep only the combinations of the factors for which this holds, e.g. 'B1_capacity + B2_capacity <= 10' (a factor path with every character that is not a letter or digit as _). |
| `derived` | string | — | Metrics computed per replication from the others and the study's factors (named as in where: B1.capacity -> B1_capacity), 'name=expression;...' (e.g. 'days=floor(span/24)', 'profit=10*out-100*B1_capacity'); reported as mean +- half-width like them. |
| `confidence` | double | `0` | Confidence level of the half-widths (0 = 0.95). |
| `warmup` | double | `-1` | Warm-up time: statistics start after it (-1 = the model's). |
| `noProgress` | double | `-1` | End condition: stop a run when no item has moved for this time while items wait (end reason NoProgress: a stall beside a periodic signal or reaction; 0 = off, -1 = the model's). |
| `compareTo` | string | — | A scenario (its name, its 1-based position, or a layout's name when one scenario runs it) the others are compared with: each other scenario gets paired = per metric the mean difference to it over the runs of the same seed and its half-width (common random numbers: far tighter than comparing two means). |
| `experimenter` | string | — | Run a scene Experimenter's study (its factors, scenarios, metrics and settings); horizon, replications other than 1, seed other than 1 and the metrics given here override / are added. |
| `horizon` | double | `-1` | Horizon the run would use, echoed in settings (-1 = the model's). |
| `replications` | int | `1` | Replications the run would use, echoed in settings (a scenario's own replications win). |
| `seed` | int | `1` | First seed the run would use, echoed in settings. |
| `design` | string | — | How the scenarios are picked from the factors: full (the default, every combination); fractional[:III\|IV\|V] a two-level fractional factorial for screening (two levels per factor; the smallest design of that resolution, IV by default); lhs:n a Latin hypercube of n scenarios over each factor's range min\|max (integers when both bounds are). The settings name the design. |
| `maxScenarios` | int | `0` | Scenarios the study may have (0 = the project's limit, by default 10,000): a larger study is refused before anything is enumerated, with its count and what multiplies it. Raise it on purpose only. |
| `maxRuns` | int | `0` | Runs (scenarios x replications) the study may have (0 = the project's limit, by default 100,000); a search: its candidates x replications. Raise it on purpose only. |
| `layouts` | string | — | Layouts of the scene to compare (simulean_layout), 'base; U-line; Two docks' or all: each is a level of the factor layout, crossed with factors= (one that only some layouts have is n/a in the others), or named by the scenarios= ("layout": "U-line"). Needs the scene saved; it is left as it was. Each layout takes some seconds to make before the first run. Empty = the model as it stands. |

### `simulean_vocabulary`

The names the SimuLean commands use, from the code: every command argument grouped by concept (object, factors, horizon…; retired names listed), the factor / metric / result scopes, the path grammar with an example per form, the statistics per scope, the state names (declared, and the scene model's), the expression roots / built-ins / functions, the option enums and the catalog keys with their rule. Read-only. By default an index of its sections (each one's size and what it holds: the whole is over what a tool answer holds); section= answers them.

| Argument | Type | Default | |
|---|---|---|---|
| `root` | string | — | Model root GameObject whose built model adds its state names (empty = the scene's model, if any). |
| `section` | string | — | The sections answered: one (arguments, retired, scopes, paths, statistics, states, expressions, options, catalog), several comma-separated, a part of one (arguments.study: a concept; expressions.functions) or all (the whole vocabulary, ~80 KB); empty = the index. |

## Building

### `simulean_add_element`

Place a Library entry (element, tool or preset) in the open scene, as the SimuLean window does. A preset of several parts gives its name to them ('L9' → 'L9 Machine') and is moved, renamed and removed by it. Undoable.

| Argument | Type | Default | |
|---|---|---|---|
| `type` | string | required | A Library name or component type (simulean_types). |
| `name` | string | — | GameObject name (empty = the Library's, made unique); the parts of a preset carry it in place of the preset's own. |
| `x` | float | `0` | World X (x, y, z all 0 = not given: a List, Downtime or Reaction then goes beside the model, in a row behind it). |
| `y` | float | `0` | World Y. |
| `z` | float | `0` | World Z. |
| `parent` | string | — | Parent GameObject (name or path); empty = its hierarchy group. |
| `itemView` | string | — | A Delay's drawing (view only, results unchanged): Conveyor — its items travel along a path through its own model (its pieces' Path_n in piece order, then conveyor.waypoints), turning on its turntables; empty = its layout. Changed later with simulean_set key=itemView. |
| `route` | string | — | A conveyor lane (type=Conveyor) along this centre line 'x,z;x,z;…' (world metres, on the floor at y; x / z are not used): one lane whose bed is shaped by it — a straight per segment and an arc at each point that turns (radius 1.8 lane widths, at least 0.8 m) —, roller top 0.85 m, the lane's exit at the last point and its length the centre line's. |
| `laneWidth` | float | `0` | With route: the lane's width in metres (0 = 0.76, a carton lane; 0.56 a tote lane). |

### `simulean_set`

Set a field of an element or tool (simulean_params lists them): a name or path such as 'capacity', 'delayStrategy.constantValue', 'processBy.team' (object fields take a GameObject name, or an asset path such as 'Assets/…/Doctor.prefab'), 'mode' (enums by name), lists comma-separated; a list item's field as 'actions[0].kind' (an index past the end adds items), or items by id or pattern in place of the index: 'lanes[B0_S0_L0].node', 'lanes[B0_*].node' (* any text, ? one character, \| alternatives; answers matched / items), or by a field: 'edges[nodeA=In 1a.*].capacity' (an object field by its name; & between terms that must all hold); an element's user property as 'properties.NAME' (created when missing; a number, or else a text). remove=true takes items out of a list instead (no value): the key's last index chooses them — 'edges[3]', 'zones[Bridge*]', 'edges[nodeA=In 1a.*\|nodeB=In 1a.*]' — and the answer lists them (removed, items, left); a match of nothing is refused. An expression field is checked as it is set: a text that does not parse, or reads a root / function its place does not serve, is refused; an element it names that the scene does not have is a warning. Undoable.

| Argument | Type | Default | |
|---|---|---|---|
| `object` | string | required | The element or tool (GameObject name or hierarchy path). |
| `key` | string | required | Field name or path. |
| `value` | string | required | The value as text (required unless remove); "" clears the field: an empty text or list, no object reference. |
| `remove` | bool | `false` | true = take the list items the key's last index chooses out of the list (an index, an id or pattern, or field=pattern); no value. |

### `simulean_connect`

Connect two elements: 'to' is added to the Next Elements of 'from' (item flow). Two transport nodes: a track of their network (paths of walking items and vehicles), both ways or oneWay. Two generated conveyors (Conveyor lanes drawn by their own rollers, straight or shaped, and Transfers) are joined where they meet (piece=): in line, a gap or overlap up to 3 m is closed by the lane before and a side offset up to 0.1 m by moving the lane after onto the line; a heading change end to end gets a corner Transfer where the centre lines meet, both lanes trimmed to its ports (piece=curve: an arc at the start of 'to' instead); 'from' ending on the side of 'to' splits 'to' there around a side Transfer, a merge ('to' keeps its name upstream, its downstream part is '<to> 2'); 'to' starting on the side of 'from' splits 'from' around a side Transfer, a divert (route it by the Transfer's outputStrategy); a lane to or from a Transfer gets a port on a free side of it. Each lane's length becomes its drawn centre line (the answer's lanes: before → after). Planned before anything changes: a joint that cannot be laid refuses the connect with the reason; connecting again lays nothing more. Other elements are connected only. Between two flow elements of the Continuous module the connection carries material (a pipe, drawn from the outlet to the inlet), else items; ends that do not fit are refused with the reason (items reach a flow only through a Flow Discharge, a flow becomes items through a Flow Batcher or Filler). Undoable.

| Argument | Type | Default | |
|---|---|---|---|
| `from` | string | required | Upstream element (name or path). |
| `to` | string | required | Downstream element (name or path). |
| `piece` | string | `"auto"` | Two conveyors: auto (default: the joint they need — a hand-over in line, a corner Transfer, a side Transfer, a port — or refused with the reason), none (connect only), curve (an arc at the start of 'to' instead of a corner Transfer) or transfer (a Transfer where one goes). An angled inlet is a side Transfer (merge is no longer a piece). |
| `laneWidth` | float | `0` | With a joint: the width in metres the lanes it joins are set to first; 0 = as they are. |
| `oneWay` | bool | `false` | Two transport nodes: a track travelled only from 'from' to 'to' (default: both ways). |

### `simulean_disconnect`

Undo simulean_connect: 'to' leaves the Next Elements of 'from' (the outputs after it move up one index); between two transport nodes, their track is removed. Undoable.

| Argument | Type | Default | |
|---|---|---|---|
| `from` | string | required | Upstream element (name or path). |
| `to` | string | required | Downstream element (name or path). |

### `simulean_add_team`

Place a resource team (operators, cranes, vehicles…) with n members. Pass its kind (operator, agv, forklift, tugger, pallet truck, stacker crane, hall crane, robot…): the members get that kind's 3D model and realistic speed (m/s), as the Library's team presets. A kind is a preset over the team component's defaults: it sets only the members' 3D model, speed = the kind's m/s and units = Physical (a robot also gets its arm cell); every other field keeps the component default. Without a kind, a team named after one (AGVs, Forklifts…) is of that kind; otherwise its members get the look of their travel (Network: an AGV, Axes: a crane, else an operator) and the component default: speed 1 with units = Model (1 distance unit per model time unit, not m/s). So kind=operator gives 1.2 m/s, no kind 1 distance unit per time unit. Assign it with simulean_set <station> processBy.team <team> (or transportBy.team). The answer gives speed, units and speedFrom (the kind, the name or the default). Undoable.

| Argument | Type | Default | |
|---|---|---|---|
| `name` | string | required | Team name. |
| `members` | int | `1` | Number of members. |
| `travel` | string | — | Travel mode (TeamTravel: Straight — the default: straight lines between the elements —, Abstract — no travel —, Network, Grid, Matrix, Axes…); empty = the default. |
| `x` | float | `0` | World X (x, y, z all 0 = not given: the team goes in front of the model, not on an element). |
| `y` | float | `0` | World Y. |
| `z` | float | `0` | World Z. |
| `parent` | string | — | Parent GameObject (name or path); empty = its hierarchy group. |
| `kind` | string | — | Member kind: its 3D model and speed in m/s — operator, doctor, nurse, fitter, welder, painter, outfitter (1.2); bed / stretcher / wheelchair porter, pallet truck, agv, hall crane, level luffing crane (1.0); forklift (2.5); tugger, baggage train (a tractor and three carts), stacker crane (2.0); lorry, map lorry (22.2; the second drawn small, for the roads of a map); robot, vacuum robot, welding robot (1.5); goliath crane (0.6); spmt (0.8); welding gantry (0.5). Plurals and aliases accepted; setters, mechanics and other walking staff: operator. A kind sets the model, that speed and units = Physical (m/s), nothing else. Empty = the look of its travel and the component default: speed 1, units = Model (1 distance unit per model time unit). |

### `simulean_load_table`

Give a Schedule Source its arrivals (columns Time, Name, Q, labels), a RateTable Source its periods (columns Start, Rate, Name, labels: a table with Start and Rate and no Time puts the source in RateTable mode), or a station with a setup its setup matrix (columns from, to, time), from a table file (CSV, .data or Excel): a Data Table named after the source / '<station> setup matrix' reads the file (created or reused) and is loaded; or a Storage its stock at time 0 (columns lane, position, type, labels: one row per load; Data Table '<storage> contents', checked against its lanes); or a Data Table of the scene the file its expressions read (any columns); with readAtRun the runs read the file as it is when they start.

| Argument | Type | Default | |
|---|---|---|---|
| `object` | string | required | The Source, a station with a setup, a Storage or a Data Table (name or path). |
| `file` | string | required | Table file: absolute, or relative to the project or to Assets/ — keep it in the model's folder (Assets/SimuLeanModels/<Model>/file.csv; a bare name is not looked up there). Read into the scene, not copied. |
| `sheet` | string | — | Excel sheet (empty = the first). |
| `readAtRun` | bool | `false` | Read the file at each run start (else the loaded copy). |

### `simulean_import_roads`

Make the network of the scene from the roads and places of map files (GeoJSON, as a GIS program exports a layer, or OpenStreetMap XML .osm; longitude and latitude). It looks first: what the data lack or call by names of their own comes back as questions and nothing is imported (imported=false). Show the person the questions and what is proposed, then call again with answers (and assume=true when they agree with the proposals). Imported: the roads are saved as an asset of the project, each place is a Transport Node to give as location, and the roads are painted by class. Real lengths and speed limits; one-way streets kept. report says what was read, assumed and left out: read it. Give the team travel=Network and routeBy=Time. Again on the same network: the answers are remembered, the roads are replaced and the places moved; changes says which, and the km and the limits of the classes of road that change. The elements on a place keep it as location and are not moved with it: a warning names those left away from it.

| Argument | Type | Default | |
|---|---|---|---|
| `file` | string | required | Map files, separated by ';' (roads in one and places in another, for instance): absolute, or relative to the project. |
| `object` | string | — | The Transport Network that takes them (empty = the scene's, or a new one). |
| `answers` | string | — | What the data mean, as JSON by the questions' keys: {"classProperty":"kind","classes":{"A-road":90,"Farm":"no","Toll":{"kmh":120,"like":"motorway"},"(rest)":50}}. A class: km/h, no (left out) or a class it is like. Also tolerance (metres the drawing may be from the road, 5) reach (metres from a place to its road, 500) and elsewhere (yes: a map far from the one the network had is meant, and the model stops warning of it). |
| `assume` | bool | `false` | true: the person agrees with every proposal an earlier call showed. |
| `tag` | string | — | The tag of the points that are places, 'shop' or 'amenity=hospital' (empty = every point of a GeoJSON file, none of an OpenStreetMap one). For one file only: answers={"tag":{"town.osm":"shop"}}, which goes before this. It replaces the tags of an earlier import, those of one file too: say them again; only a file that was given none ("") keeps having none. |
| `scale` | float | `-1` | Metres of the ground in a metre of the scene (-1 = the last import's, or 100). |

### `simulean_place_model`

Place a 3D model of the library (decoration: furniture, beds, walls…) in the open scene: a model folder name (e.g. HospitalBed), a file under it (WaitingChairs/Seat_Table) or an asset path (.fbx / .prefab); asset=Marker places an empty named point instead (a path waypoint, an item position, a camera target); asset=Box a coloured placeholder box (box='L,W,H' m, colour=, name=) standing in for a model not imported yet, and instead=<name> later puts a model in the place of every placed object of that name (its position, turn, parent and name kept). Empty asset = the list of library models. At x / y / z, or beside an object (near= side= gap= align=, in its own frame, turned with it); count= copies in a row (along that side, else along the model's own X) step= m apart. Answers what was placed (a row: the count and the first 20 copies; detail=full all) and the layout's problems naming it. action=dress dresses the scene round the model by kits instead (kits=floor,building,cranes,markings,decor,lighting; default floor,cranes,markings,decor): the floor fitted with margin= m, a hall with doors at the sources and exits (height=; or of the size hall= at origin= with the doors= listed), columns under a crane runway that has none, area zones and the walkway, the packs' decoration by role, a sun — tagged as generated, so dressing again keeps what is as planned and follows a re-layout, clear=true removes it (never what was placed by hand), objects= dresses a part, preview=true changes nothing; it answers a line per kit and the problems left. Undoable as one step. action=check reads a model as text instead, placing nothing: a library model (asset=) or a placed object (object=) — its size L × W × H, the pivot, triangles and renderers per LOD with the LODGroup's heights, each material's shader and assigned maps, and its named sockets (child transforms) with their offsets.

| Argument | Type | Default | |
|---|---|---|---|
| `asset` | string | — | Library 3D asset (folder, folder/file) or asset path; Marker = an empty named point; Box = a placeholder box (box=, colour=); empty = list them. |
| `name` | string | — | GameObject name (empty = the model's; a row's copies get ' 1', ' 2'…). |
| `x` | float | `0` | World X. |
| `y` | float | `0` | World Y. |
| `z` | float | `0` | World Z. |
| `rotY` | float | `0` | Rotation about the vertical axis (degrees; with near: from the near object's turn). |
| `scale` | float | `1` | Uniform scale. |
| `parent` | string | — | Parent GameObject (name or path); empty = a root 'Decor' group. |
| `near` | string | — | Place it beside this object instead of at x / z (name or path): its footprint on side= of the other's, gap= m clear. |
| `side` | string | — | With near: front, back, left, right, upstream or downstream, in the near object's own frame (front = its −Z, where its front faces; back = +Z; upstream = left = −X; downstream = right = +X). |
| `gap` | string | — | With near: the clear distance between the two footprints (m; empty = 1, an aisle; 0 = touching; negative = into it). |
| `align` | string | — | With near: how it (or the row) lines up along that side — center (default); upstream / downstream in front or behind; front / back beside an end. |
| `count` | int | `1` | Copies in a row (default 1): along the near object's side, else along the model's own X (rotY). |
| `step` | string | — | With count: metres between the copies' centres (empty = their own size along the row: side by side). |
| `along` | string | — | With count and no near: the model's own axis the row runs along — x (default) or z (the kit pieces — building, conveyors, process lines — tile along their own Z). |
| `detail` | string | — | full = a row's every copy (default: the first 20); with action=dress every object made. |
| `action` | string | — | dress = dress the scene round the model by kits (no asset); check = read a model as text (asset= or object=), placing nothing; empty = place one model (or a row). |
| `kits` | string | — | With action=dress: floor, building, cranes, markings, decor, lighting, all (comma-separated; empty = floor,cranes,markings,decor; with objects=: markings,decor). |
| `margin` | string | — | With action=dress: metres the floor leaves round the model (round the hall with kits=building) and the hall round the model (at least 1.5; empty = 3). |
| `height` | string | — | With action=dress kits=building: the hall's wall height in metres (4–25; empty = 8.18, higher over a crane). |
| `objects` | string | — | With action=dress: the part dressed 'A;B' (elements or groups) — its markings and decoration only. |
| `clear` | bool | `false` | With action=dress: remove the dressing of the kits (all of it with no kits=; the floor back to its size), never objects placed by hand. |
| `preview` | bool | `false` | With action=dress: answer what it would make, remove and keep, and change nothing. |
| `roofBeams` | bool | `true` | With action=dress kits=building: the roof beams over the frames (false = none: a hall seen from above, the overview of a demo). |
| `object` | string | — | With action=check: a placed object to read (name or path) instead of a library asset. |
| `box` | string | — | With asset=Box: the placeholder box's size 'L,W,H' in metres (length along its X, width along its Z, height), its pivot at its bottom centre, e.g. '1.2,1.2,2.2'. |
| `colour` | string | — | With asset=Box: its colour, '#RRGGBB' or a name (red, yellow, grey…; empty = light grey). |
| `instead` | string | — | The placed objects of this name (decoration, project prefabs, placeholder boxes; Name#n one of them) the model takes the place of: each replaced at its position, turn about the vertical, parent and name. |
| `hall` | string | — | With action=dress kits=building: the hall's inside size 'X,Z' in metres instead of fitted round the model (rounded up to the kit's 2 m cells), e.g. '60,40'. |
| `origin` | string | — | With hall=: the hall's south-west inside corner 'x,z' (world, m); empty = the hall centred on the model. |
| `doors` | string | — | With action=dress kits=building: the hall's doors instead of one at each source and exit — 'wall:position[:type]' separated by ';': wall south / east / north / west, position the door's centre along it (world X on south / north, Z on east / west), type sectional or dock (4 m, default) or personnel (2 m); none = no door. Doors snap to the wall's 2 m cells and keep a cell apart: dock doors 6 m apart at the closest. |
| `hiddenParts` | string | — | Parts of the placed model to hide, by name (any depth, a part's levels of detail with it), e.g. 'Roof,Glazing' — as a station's hiddenParts; kept in the scene (change it later with simulean_set object=<placed> key=hiddenParts). With instead= the replaced objects' hidden parts are kept unless given. |

### `simulean_remove`

Delete a SimuLean object (element, team, list, data table, reaction, tool…) with what it contains; every reference to it in other objects (Next Elements, processBy.team, pushToList, dataTable, reaction / downtime targets…) is cleared and listed (a transport node's tracks are removed with it), and texts that still name it are warned. A room or a group of parts placed by a preset is removed whole by the name it was placed with. Decoration — a placed library model, a marker, an instance of a project prefab (a placeholder), an instance whose prefab is missing (by its plain name) in the active scene — is removed as it is; never an asset, a part of a prefab instance or an object of another scene. objects='A;B' removes several; missing=true removes the instances whose prefab is missing (of the names given, else all of the active scene's). One undo step.

| Argument | Type | Default | |
|---|---|---|---|
| `object` | string | — | The object (name or path). |
| `key` | string | — | Not taken: the whole object is removed. Given, nothing is removed and the answer says how to clear a field. |
| `objects` | string | — | Several objects 'A;B' (names or paths), removed in one undo step. |
| `missing` | bool | `false` | true = remove the instances whose prefab asset no longer exists: those named by object / objects (every one of each name, by its plain name), else every one in the active scene. simulean_validate lists them. |

### `simulean_rename`

Rename a SimuLean object (its GameObject name, and the team / list / table name it carries): the new name must be free. A group of parts placed by a preset gives it to those that carry its name ('L1 Machine' → 'L9 Machine'; parts lists them, and the others keep theirs), in its own texts too. A function of an expression that reads it (get('Queue', 'x')) follows the new name (renamedInTexts lists them); other texts that name the old one are warned, not changed. What draws random numbers draws others under another name, as with another seed: warned. Undoable.

| Argument | Type | Default | |
|---|---|---|---|
| `object` | string | required | The object (name or path). |
| `newName` | string | required | The new name. |

### `simulean_move`

Move an element, a team, a tool, or a room or a group of parts placed by a preset (by the name it was placed with) on the floor with what it holds (a rack its lanes, a team its members — those with a spawn point or a home node stay there), its turn kept, its height too unless y= is given: to x / z (world, metres), or beside another object (near= side= gap= align=, in that object's own frame). Answers where it stood and stands, its footprint, the footprints it now overlaps (near=: and the layout's other problems naming it) and, when its place enters a run, the warning 'travel distances changed': an element a Straight or Grid team walks to (one without a location node), such a team without a home node (where its members start), a transport node (its tracks' lengths). action=arrange lays out the whole model (or objects=) from its flow: stages along +X, branches in rows along Z, spacing from the footprints plus the aisle, teams on the open side of the stations they serve, lists, downtimes and reactions in a row behind, location nodes with their elements (style, origin, keep, rotate, preview=true changes nothing); it answers the count, one row per object moved (the first 20; detail=full all) and the problems left. Undoable as one step.

| Argument | Type | Default | |
|---|---|---|---|
| `object` | string | — | The element, team or tool to move (name or path); not with action=arrange. |
| `x` | string | — | World X to move it to (m); with z, or near= instead. |
| `z` | string | — | World Z to move it to (m). |
| `near` | string | — | Place it beside this object instead of at x / z (name or path): its footprint on side= of the other's, gap= m clear. |
| `y` | string | — | World height of its origin (m): alone it goes straight up or down; with x / z or near= it is set too. Empty = kept. |
| `rotY` | string | — | Turn it to this heading (degrees about the vertical, world): alone it turns in place; with x / z or near= it is turned first (near= then places the turned footprint). |
| `side` | string | — | With near: front, back, left, right, upstream or downstream, in the near object's own frame (front = its −Z, where its front faces; back = +Z; upstream = left = −X; downstream = right = +X). |
| `gap` | string | — | With near: the clear distance between the two footprints (m; empty = 1, an aisle; 0 = touching; negative = into it). |
| `align` | string | — | With near: how it lines up along that side — center (default); upstream / downstream in front or behind; front / back beside an end (upstream, downstream, left, right). |
| `action` | string | — | arrange = lay out the whole model (or objects=) from its flow; empty = move one object. |
| `style` | string | — | With action=arrange: line (default), u (the line folds back behind itself after half its stages) or grid (stages in columns, wrapping into bands behind, about √stages columns). |
| `origin` | string | — | With action=arrange: 'x,z' where the line starts — the first stage's upstream edge, on the main row's axis (empty = where the main row starts now, so arranging twice moves nothing the second time). |
| `aisle` | string | — | With action=arrange: the clear gap between footprints (m; empty = 1; 3 for forklifts). |
| `objects` | string | — | With action=arrange: the part arranged 'A;B' (objects, or groups whose objects are arranged; empty = the whole model). |
| `keep` | string | — | With action=arrange: objects left where they are 'A;B' (elements, teams, tools, nodes); the columns that would come closer than the aisle move downstream past them. |
| `rotate` | bool | `false` | With action=arrange: turn the elements and teams so the flow runs along their own +X (fronts to −Z; a U's return leg turned 180°). Default false: their turns are kept. |
| `preview` | bool | `false` | With action=arrange: answer the moves and the problems they would leave, and change nothing. |
| `detail` | string | — | With action=arrange: full = every row of the moves (default: the first 20). |

## Building in bulk

### `simulean_apply`

Run a list of edits in one call, all or nothing (one undo step). Every operation is tried: on errors nothing is changed and the answer names every bad operation (a later one may fail because of an earlier one). validateOnly=true checks the list the same way and changes nothing. JSON array of {"op": …}: add (type name x y z parent), set (object key value; or object key remove=true: list items taken out, as simulean_set), connect (from to; two transport nodes: oneWay=true for a track one way) / disconnect (from to), reorder (object next), remove (object), rename (object newName), move (object x z, or object near side gap align: as simulean_move, beside another object without coordinates; rotY turns it), add_team (name members travel kind x y z parent; without x / y / z it is placed once the whole list is applied, in front of the model, so it does not stand on an element the list adds later), invoke (object action; not run by validateOnly), place_model (asset name x y z rotY scale parent near side gap align count step along box colour hiddenParts: as simulean_place_model), load_table (object file sheet readAtRun: as simulean_load_table), repeat (group count offset names = a pattern with {i}, connectFrom connectTo), each (many alike from a table: rows = a CSV file or a list of objects, or count; let = names worked out per row; do = the operations of one row — a let may join a list into one text: {"rows" or "count", "text", "when", "join": " + "} —, with holes ${column}, ${i\|00}, ${c < 5 ? 6 : 58} in any text, and "when" = only the rows where it holds; save = keep the template with the model; validateOnly shows the first row written out). add, add_team and set take "set": {key: value, …}, several fields at once; a list of objects such as a reaction's actions is given whole.

| Argument | Type | Default | |
|---|---|---|---|
| `operations` | string | required | JSON array, e.g. [{"op":"add","type":"UnityQueue","name":"Q1","x":2}, {"op":"set","object":"Q1","key":"capacity","value":5}, {"op":"connect","from":"Src","to":"Q1"}]. |
| `validateOnly` | bool | `false` | Check every operation (each one tried, then all undone) and report all the bad ones; the scene is not changed. |
| `detail` | string | `"summary"` | summary (default: the count per kind of operation, the objects created — their names as placed —, the racks rebuilt and every warning) or full (one result per operation). |

### `simulean_repeat`

Copy a group of objects (elements, with their children) N times, each copy moved by the offset and renamed by the pattern (a group placed by a preset gives its copy's name to the parts that carry its own: 'L9' → 'L9_1', 'L9 Machine' → 'L9_1 Machine'; with a pattern without {name} the others get it before theirs); connections inside the group point to the copy's own members, connections to objects outside it are kept. A member that a function of a copy's expressions reads (get('Queue', 'x')) becomes the copy's own member (renamedInTexts lists them); other texts that still name the original are warned, not changed. connectFrom 'Outside>Member;…' connects an outside element to each copy's member; connectTo 'Member>Outside;…' each copy's member to an outside element. The copies join the downtimes that stop their original, and the notes say which and how to take one out. One undo step.

| Argument | Type | Default | |
|---|---|---|---|
| `group` | string | required | The objects to copy, 'A;B;C' (names or paths). |
| `count` | int | `1` | Number of copies. |
| `offset` | string | — | Move of each copy from the previous one, 'x,y,z' (e.g. '0,0,6'). |
| `names` | string | — | Name pattern of the copies: {name} = the original's, {i} = the copy's number 1…N, which the pattern must hold, for one copy too (default '{name}_{i}'). |
| `connectFrom` | string | — | Outside elements feeding each copy: 'Router>Queue;…' (Queue = the member of the group). |
| `connectTo` | string | — | Each copy feeding outside elements: 'Station>Exit;…'. |

### `simulean_invoke`

Run an action of an object's components: one marked for agents ([SimuLeanAction]: fill a travel matrix, rebuild a floor zone, bake a walk grid…) or a context-menu action. Without action, lists them. Undoable.

| Argument | Type | Default | |
|---|---|---|---|
| `object` | string | required | The object (name or path). |
| `action` | string | — | The action's method name or menu label (empty = list them). |

## Running and studying

### `simulean_run_headless`

Run the scene's model headless (the scene is not changed) and return per scenario the end reasons counted, the named metrics (6 significant digits) and, when a run deadlocked or stalled, the model block (makespan, deadlock and stall times…); with detail=full (the default without metrics) every digit, the model block, the elements' (input, output, content, stay, utilisation), resources', teams' and lists' KPIs and each run's end reason and metric values (perRun). An answer over ~40 KB is a table of the first scenarios plus page: the arguments (top, offset, sort) that read every scenario, a page at a time, with simulean_results action=read.

| Argument | Type | Default | |
|---|---|---|---|
| `horizon` | double | `-1` | Horizon in model time units (-1 = the model's). |
| `replications` | int | `1` | Replications (seeds seed, seed+1, …). |
| `seed` | int | `1` | First seed. |
| `factors` | string | — | Catalog overrides 'path=value;…' (e.g. 'Buffer.capacity=4;team:Crew.members[skill=weld]=3'); a value list 'path=1\|2\|4' makes one scenario per level. Or JSON: {"Buffer.capacity": [2, 4], "Src.tableSource": "sql: SELECT a; b"} (values may then hold ; = \|). |
| `metrics` | string | — | Named metrics 'name=path;…' (e.g. 'span=model.makespan;out=Sink.input'), or JSON {"span": "model.makespan", "out": "Sink.input"}. |
| `root` | string | — | Model root GameObject (empty = the scene's model). |
| `detail` | string | — | 'metrics' = the named metrics per scenario to 6 significant digits, the model block when a run stalled (the default when metrics are given: small enough for an agent's context); 'full' = every digit, the model block, every element's and resource's KPIs (an element's tallies too, under their metric names) and perRun (each run's end reason and metric values). |
| `scenarios` | string | — | Explicit scenarios instead of factors (JSON): [{"name": "A", "Buf.capacity": 2, "replications": 5}, ...] - every scenario gives every factor. |
| `where` | string | — | Keep only the combinations of the factors for which this holds, e.g. 'B1_capacity + B2_capacity <= 10' (a factor path with every character that is not a letter or digit as _). |
| `derived` | string | — | Metrics computed per replication from the others and the study's factors (named as in where: B1.capacity -> B1_capacity), 'name=expression;...' (e.g. 'days=floor(span/24)', 'profit=10*out-100*B1_capacity'); reported as mean +- half-width like them. |
| `confidence` | double | `0` | Confidence level of the half-widths (0 = 0.95). |
| `warmup` | double | `-1` | Warm-up time: statistics start after it (-1 = the model's). |
| `file` | string | — | Also record every item's stay in each element (start, end) and write it to this project-relative CSV (e.g. Temp/simulean_trace/run.csv; columns run, scenario, replication, item, element, start, end): one run to the end gives, e.g., the whole progress curve. The answer gives the file and the rows per scenario, never the rows. Empty = no trace. |
| `timeline` | string | — | Also record the state intervals of every element and resource (team member) and write them to this project-relative CSV (e.g. Temp/simulean_trace/timeline.csv; columns run, scenario, replication, scope (element \| resource), name, state, start, end; one row per stretch in one state, from the run's start or its warm-up to its end): when each station worked, waited, was blocked or stopped and each member was busy, idle or off shift (the state names: simulean_vocabulary section=states). The answer gives the file and the rows per scenario, never the rows. Empty = no timeline. |
| `compare` | string | — | Compare each scenario's run with a recorded history: a project-relative CSV or Excel file with columns item (the item's name in the job trace, or that name without its number when items have names of their own), station (an element, or the common name of parallel ones: Lathe = Lathe 1, Lathe 2), start, end (empty = not yet) and optional crew (member names, ';') and weight (e.g. planned hours). The runs record their timeline; each scenario gets comparison = start / end errors (avg, p90, max, bias; model - real), jobs finished, same station, crew overlap, order (Kendall's tau per station) and progress, up to the run's end (its first replication), and the per-job table goes to Temp/simulean_trace/<history>_comparison.csv. See docs/agents/topics/history.md. Empty = no comparison. |
| `noProgress` | double | `-1` | End condition: stop a run when no item has moved for this time while items wait (end reason NoProgress: a stall beside a periodic signal or reaction; 0 = off, -1 = the model's). |
| `compareTo` | string | — | A scenario (its name, its 1-based position, or a layout's name when one scenario runs it) the others are compared with: each other scenario gets paired = per metric the mean difference to it over the runs of the same seed and its half-width (common random numbers: far tighter than comparing two means). |
| `experimenter` | string | — | Run a scene Experimenter's study (its factors, scenarios, metrics and settings); horizon, replications other than 1, seed other than 1 and the metrics given here override / are added. |
| `top` | int | `0` | A page of the answer: how many scenarios it gives (0 = 25); an answer over ~40 KB gives a table of the first ones and the arguments of its pages. |
| `sort` | string | — | A page's order: a metric (ascending), -metric or 'metric desc' descending (empty = the plan's order; a large answer's table: the first metric). |
| `offset` | int | `0` | A page's first scenario, from 0 (the answer's page.next gives the next page). |
| `design` | string | — | How the scenarios are picked from the factors: full (the default, every combination); fractional[:III\|IV\|V] a two-level fractional factorial for screening (two levels per factor; the smallest design of that resolution, IV by default); lhs:n a Latin hypercube of n scenarios over each factor's range min\|max (integers when both bounds are). The settings name the design. |
| `maxScenarios` | int | `0` | Scenarios the study may have (0 = the project's limit, by default 10,000): a larger study is refused before anything is enumerated, with its count and what multiplies it. Raise it on purpose only. |
| `maxRuns` | int | `0` | Runs (scenarios x replications) the study may have (0 = the project's limit, by default 100,000); a search: its candidates x replications. Raise it on purpose only. |
| `layouts` | string | — | Layouts of the scene to compare (simulean_layout), 'base; U-line; Two docks' or all: each is a level of the factor layout, crossed with factors= (one that only some layouts have is n/a in the others), or named by the scenarios= ("layout": "U-line"). Needs the scene saved; it is left as it was. Each layout takes some seconds to make before the first run. Empty = the model as it stands. |

### `simulean_run_start`

Start simulean_run_headless in the background (same arguments) and return at once: a long study no longer blocks the editor or times the MCP out. Poll simulean_run_status; one run at a time.

| Argument | Type | Default | |
|---|---|---|---|
| `horizon` | double | `-1` | Horizon in model time units (-1 = the model's). |
| `replications` | int | `1` | Replications (seeds seed, seed+1, …). |
| `seed` | int | `1` | First seed. |
| `factors` | string | — | Catalog overrides 'path=v1\|v2;…' or JSON, as simulean_run_headless. |
| `metrics` | string | — | Named metrics 'name=path;…' or JSON, as simulean_run_headless. |
| `root` | string | — | Model root GameObject (empty = the scene's model). |
| `detail` | string | — | 'metrics' or 'full', as simulean_run_headless. |
| `scenarios` | string | — | Explicit scenarios instead of factors (JSON): [{"name": "A", "Buf.capacity": 2, "replications": 5}, ...] - every scenario gives every factor. |
| `where` | string | — | Keep only the combinations of the factors for which this holds, e.g. 'B1_capacity + B2_capacity <= 10' (a factor path with every character that is not a letter or digit as _). |
| `derived` | string | — | Metrics computed per replication from the others and the study's factors (named as in where: B1.capacity -> B1_capacity), 'name=expression;...' (e.g. 'days=floor(span/24)', 'profit=10*out-100*B1_capacity'); reported as mean +- half-width like them. |
| `confidence` | double | `0` | Confidence level of the half-widths (0 = 0.95). |
| `warmup` | double | `-1` | Warm-up time: statistics start after it (-1 = the model's). |
| `file` | string | — | Also record every item's stay in each element (start, end) and write it to this project-relative CSV (e.g. Temp/simulean_trace/run.csv; columns run, scenario, replication, item, element, start, end): one run to the end gives, e.g., the whole progress curve. The answer gives the file and the rows per scenario, never the rows. Empty = no trace. |
| `timeline` | string | — | Also record the state intervals of every element and resource (team member) and write them to this project-relative CSV (e.g. Temp/simulean_trace/timeline.csv; columns run, scenario, replication, scope (element \| resource), name, state, start, end; one row per stretch in one state, from the run's start or its warm-up to its end): when each station worked, waited, was blocked or stopped and each member was busy, idle or off shift (the state names: simulean_vocabulary section=states). The answer gives the file and the rows per scenario, never the rows. Empty = no timeline. |
| `compare` | string | — | Compare each scenario's run with a recorded history: a project-relative CSV or Excel file with columns item (the item's name in the job trace, or that name without its number when items have names of their own), station (an element, or the common name of parallel ones: Lathe = Lathe 1, Lathe 2), start, end (empty = not yet) and optional crew (member names, ';') and weight (e.g. planned hours). The runs record their timeline; each scenario gets comparison = start / end errors (avg, p90, max, bias; model - real), jobs finished, same station, crew overlap, order (Kendall's tau per station) and progress, up to the run's end (its first replication), and the per-job table goes to Temp/simulean_trace/<history>_comparison.csv. See docs/agents/topics/history.md. Empty = no comparison. |
| `noProgress` | double | `-1` | End condition: stop a run when no item has moved for this time while items wait (end reason NoProgress: a stall beside a periodic signal or reaction; 0 = off, -1 = the model's). |
| `compareTo` | string | — | A scenario (its name, its 1-based position, or a layout's name when one scenario runs it) the others are compared with: each other scenario gets paired = per metric the mean difference to it over the runs of the same seed and its half-width (common random numbers: far tighter than comparing two means). |
| `experimenter` | string | — | Run a scene Experimenter's study (its factors, scenarios, metrics and settings); horizon, replications other than 1, seed other than 1 and the metrics given here override / are added. |
| `design` | string | — | How the scenarios are picked from the factors: full (the default, every combination); fractional[:III\|IV\|V] a two-level fractional factorial for screening (two levels per factor; the smallest design of that resolution, IV by default); lhs:n a Latin hypercube of n scenarios over each factor's range min\|max (integers when both bounds are). The settings name the design. |
| `maxScenarios` | int | `0` | Scenarios the study may have (0 = the project's limit, by default 10,000): a larger study is refused before anything is enumerated, with its count and what multiplies it. Raise it on purpose only. |
| `maxRuns` | int | `0` | Runs (scenarios x replications) the study may have (0 = the project's limit, by default 100,000); a search: its candidates x replications. Raise it on purpose only. |
| `layouts` | string | — | Layouts of the scene to compare (simulean_layout), 'base; U-line; Two docks' or all: each is a level of the factor layout, crossed with factors= (one that only some layouts have is n/a in the others), or named by the scenarios= ("layout": "U-line"). Needs the scene saved; it is left as it was. Each layout takes some seconds to make before the first run. Empty = the model as it stands. |

### `simulean_run_status`

The background run of simulean_run_start: 'running' (runs done / in all), then 'completed' with the same answer as simulean_run_headless (over ~40 KB a table and its pages: top, offset, sort), or 'failed'. cancel=true stops it; wait=s answers as soon as the run ends (at most 55 s).

| Argument | Type | Default | |
|---|---|---|---|
| `cancel` | bool | `false` | Stop the run (the runs done so far are kept). |
| `wait` | double | `0` | Seconds to wait for the job to end (0 = answer at once; at most 55): the answer comes as soon as it ends, so poll with wait instead of sleeping. |
| `top` | int | `0` | A page of the answer: how many scenarios it gives (0 = 25); an answer over ~40 KB gives a table of the first ones and the arguments of its pages. |
| `sort` | string | — | A page's order: a metric (ascending), -metric or 'metric desc' descending (empty = the plan's order; a large answer's table: the first metric). |
| `offset` | int | `0` | A page's first scenario, from 0 (the answer's page.next gives the next page). |

### `simulean_diagnose`

Run the scene's model headless (one replication) to a time — or, with time 0, until nothing can happen any more (stall, deadlock or empty; at most the horizon) — and report its state: stalled / deadlocked and when, each element holding items, stopped or busy (state, items, what it waits for), each team's pending requests (who, how many, for how long) and members (state, task, for whom, since when), the lists, and the progress (last item movement, oldest request, longest task) with notes when the model has not moved for a quarter of the run or more although events keep it from being called stalled (shifts, reactions): facts to check — a real blocking of the design or the model's logic. factors = one level per factor (a what-if); noProgress ends the run when nothing has moved for that time (end reason NoProgress). A run that stops with an error answers it (errors) with the state it left. The scene is not changed.

| Argument | Type | Default | |
|---|---|---|---|
| `until` | double | `-1` | Model time to stop at (-1 = until nothing can happen, at most the horizon). |
| `seed` | int | `1` | Model seed of the run. |
| `factors` | string | — | Catalog overrides 'path=value;…' or JSON, one level each (as simulean_run_headless). |
| `all` | bool | `false` | List every element, not only those holding items, stopped or busy. |
| `root` | string | — | Model root GameObject (empty = the scene's model). |
| `noProgress` | double | `-1` | End condition: stop when no item has moved for this time while items wait (end reason NoProgress) - finds a stall beside a periodic signal or reaction, which keep the run from becoming idle (0 = off, -1 = the model's). |

## Optimising

### `simulean_optimize_start`

Start an optimisation in the background and return at once (poll simulean_optimize_status with wait). Either give the search here — factors (study paths with a range 'Buffer.capacity=1..10;team:Welders.members=1..4', or options 'a\|b\|c', searched over those values only; 'Site.taskOrder=*' looks for the best order of an assembly station's tasks), metrics ('name=path;…' as simulean_run_headless) and fitness (maximised expression over the metric names; negate to minimise) — or name a scene Optimizer set up in the inspector; the other arguments override its settings. Checked before it starts. One search at a time.

| Argument | Type | Default | |
|---|---|---|---|
| `factors` | string | — | Decision variables: 'path=lo..hi' (a range) or 'path=a\|b\|c' (those values only, numbers too), 'Station.taskOrder=*' (the best order of its tasks) or JSON {"path": [lo, hi]} (empty = the Optimizer's). |
| `metrics` | string | — | Observed values 'name=path;…' or JSON (empty = the Optimizer's). |
| `fitness` | string | — | Maximised expression over the metric names, e.g. 'out - 50*operators' (a name with spaces is written with _: 'Pick 1' is Pick_1); name_p80 = what 80 of each 100 replications do not go over: '-end_p80' (empty = the Optimizer's, or the only metric). |
| `optimizer` | string | — | A scene Optimizer (name or path) whose setup is used (empty = none: the search given here). |
| `algorithm` | string | — | 'genetic', 'annealing' (fewer runs), 'tabu' (whole numbers, options, orders), 'differential' (real numbers), 'bayesian' (the fewest runs, for slow models), 'every' (all the combinations of a small space) or 'random' (any AlgorithmSettings type by name; empty = the Optimizer's, else genetic). Several, 'genetic\|annealing', are compared: three searches of each, all with the same number of candidates. |
| `algorithmSettings` | string | — | The algorithm's settings 'populationSize=20;generations=10' or JSON. |
| `maxEvaluations` | int | `-1` | Stop after this many candidates (0 = the algorithm's end; -1 = the Optimizer's). |
| `maxSeconds` | double | `-1` | Stop after this many seconds (0 = no limit; -1 = the Optimizer's). |
| `replications` | int | `-1` | Runs per candidate, common random numbers (-1 = the Optimizer's, else 1). |
| `horizon` | double | `-1` | Simulated time of each run (-1 = the Optimizer's, else the model's). |
| `seed` | int | `-1` | Seed of the runs and of the algorithm (-1 = the Optimizer's, else 1). |
| `threads` | int | `-1` | Candidates simulated at once (-1 = the Optimizer's, else half the logical processors, 1 to 16). |
| `root` | string | — | Model root GameObject when no Optimizer is named (empty = the scene's model). |
| `file` | string | — | The best candidate's re-run (every replication) also records every item's stay in each element and writes it to this project-relative CSV, as simulean_run_headless file= (empty = none). |
| `timeline` | string | — | The best candidate's re-run also records the state intervals of every element and resource and writes them to this project-relative CSV, as simulean_run_headless timeline= (empty = none). |
| `maxScenarios` | int | `0` | Candidates one iteration (a generation, a batch) may build at once (0 = the project's limit, by default 10,000); a larger search is refused before it starts. |
| `maxRuns` | int | `0` | Runs (scenarios x replications) the study may have (0 = the project's limit, by default 100,000); a search: its candidates x replications. Raise it on purpose only. |

### `simulean_optimize_status`

The search of simulean_optimize_start: 'running' (iteration, candidates, best so far), then 'completed' with the best candidate (fitness, values) and its metrics re-run for every replication (mean ± half-width, min, max; from 5 on p50 and p80) and 'page', as a cut study's: its note says what is read apart and next the exact call (simulean_results action=read: the best's KPIs — elements, resources, teams, lists — paged as a study, the best candidates and the convergence history), or 'failed'. wait=s answers as soon as it ends (at most 55 s); cancel=true stops it (the best so far is kept).

| Argument | Type | Default | |
|---|---|---|---|
| `cancel` | bool | `false` | Stop the search (the best so far is the result). |
| `wait` | double | `0` | Seconds to wait for the search to end (0 = answer at once; at most 55). |

## Results and data

### `simulean_results`

Result sets: action=list (the last one and the stored ones), read (a set's metrics per scenario, mean ± half-width; the last study's answer as its command gave it, a page at a time with top / offset / sort, every digit and each run with detail=full, compareTo a scenario for paired differences; an optimisation's set also gives its best candidates and its convergence history), save (keep a set in the project's store), export (files: csv, excel, sqlite, json), chart (a PNG / SVG: kind bar \| box \| histogram \| scatter \| line \| states; yAxis and xAxis written as in a study: a named metric, a factor path or a statistic path 'last' (default), a stored set's id or its name) or delete (path= a file or folder that export, chart, simulean_capture, simulean_record_start or a run's file / timeline / compareTo wrote in this editor session under the results folder, Recordings/ or Temp/, or a run's file or a chart anywhere in the project when it was new and nobody changed it since, to the OS trash; or resultSet= the name of a set that export wrote with sqlite in this session, its rows removed from the project database, or the id (or name, without such rows) of one that save stored in this session, removed from the store for good; anything else is refused).

| Argument | Type | Default | |
|---|---|---|---|
| `action` | string | `"list"` | list \| read \| save \| export \| chart \| delete. |
| `resultSet` | string | `"last"` | 'last' (the last run / study / optimisation), a stored set's id or its name. |
| `formats` | string | `"csv"` | export: 'csv;excel;sqlite;json' (any of them). |
| `kind` | string | `"bar"` | chart: bar \| box \| histogram \| scatter \| line \| states. |
| `yAxis` | string | — | chart: the value, as a study writes it — a named metric (out), a factor (Buf.capacity) or a statistic path (Srv.utilization, Srv;Buf.utilization, *.utilization, team:*.utilization, model.makespan). |
| `xAxis` | string | — | chart: scatter's x axis (as yAxis). |
| `groupBy` | string | `"scenario"` | chart: scenario \| object \| run. |
| `title` | string | — | chart: its title. |
| `path` | string | — | chart: the file, .png or .svg (empty = Recordings/Charts/<set>_<time>.png); delete: the file or folder to delete (as the command that wrote it answered, or relative to the project). |
| `name` | string | — | save: the stored set's name (empty = the set's). |
| `detail` | string | — | read: 'metrics' (the compact answer: the named metrics, 6 significant digits) or 'full' (every digit, the model block, the elements', resources', teams' and lists' KPIs and perRun: each run's end reason and metric values); empty = as the study answered (a stored set: metrics). |
| `top` | int | `0` | read: how many scenarios a page gives (0 = 25; an answer over ~40 KB without top / offset / sort is a table of the first ones); an optimisation's set: also how many best candidates (0 = 10). |
| `sort` | string | — | read: a page's order — a metric (ascending), -metric or 'metric desc' descending (empty = the plan's order). |
| `offset` | int | `0` | read: a page's first scenario, from 0 (page.next of an answer gives the next page). |
| `compareTo` | string | — | read: a scenario (its name, its 1-based position, or a layout's name when one scenario runs it) the others are compared with on common seeds — each other scenario's paired differences, as simulean_run_headless compareTo (empty = as the study answered). |
| `changedSince` | bool | `false` | read: makes each layout of the set again and says which give another model now than the one of the results (some seconds each; the scene must be the results' model, saved, at its base). |

### `simulean_query`

The project database (SQLite): without arguments, its tables and their row counts; sql = run a statement (rows of a SELECT, at most maxRows); import = load a CSV / Excel file into a table (replacing it unless append; a SimuLean export too, its sheets by name).

| Argument | Type | Default | |
|---|---|---|---|
| `sql` | string | — | A statement, e.g. SELECT * FROM arrivals WHERE day = 2. |
| `import` | string | — | A CSV / Excel file to load (absolute or relative to the project). |
| `table` | string | — | import: the table's name (empty = the file's name, with _ for what a table's name cannot have). |
| `sheet` | string | — | import: the Excel sheet (empty = the first). |
| `append` | bool | `false` | import: add the rows to the table instead of replacing it. |
| `maxRows` | int | `50` | sql: at most this many rows in the answer. |

### `simulean_fit`

Fit distributions to data and rank them (Anderson-Darling or Kolmogorov-Smirnov): each with its parameters, the sampler spec, the p-values and a verdict. The data: values, or a column of an SQL query on the project database or of a file. into = write the best (or pick-th) fit into a distribution field (Element.field, e.g. Srv.delayStrategy; undoable).

| Argument | Type | Default | |
|---|---|---|---|
| `values` | string | — | The data, '1.2, 3.4, …'. |
| `sql` | string | — | A query on the project database; its column (or the first) is the data. |
| `file` | string | — | A CSV / Excel file; its column (or the first) is the data. |
| `column` | string | — | The column of the query / file. |
| `sheet` | string | — | file: the Excel sheet. |
| `criterion` | string | `"ad"` | 'ad' (Anderson-Darling) or 'ks' (Kolmogorov-Smirnov). |
| `top` | int | `5` | How many ranked fits to answer. |
| `into` | string | — | Write a fit into this distribution field: 'Element.field' (e.g. 'Srv.delayStrategy'). |
| `pick` | int | `1` | into: which ranked fit (1 = the best). |

## Seeing and recording

### `simulean_capture`

Render a PNG of the scene: the named objects (empty = the whole model: its elements, transport nodes, teams' members, lists, downtimes and reactions — not the floor or decoration) seen from an elevation and azimuth at the distance that fits them, or a shot of the scene's Recorder (shot=all: one contact sheet, a labelled thumbnail per shot at its start). The connections are drawn as coloured bands with arrows (flow, lists and the network's tracks by default) and an object without a mesh as a labelled disc. Returns the problems the visibility check finds (if any), the file's path, what was framed and drawn, and the camera used. A fitted framing (no distance) whose camera stands in a wall or a machine, or behind a wall that hides the objects, is taken from higher up or wider instead (reframed says what and why; distance= keeps a pose as asked). check=true renders nothing: what the framing shows, as text. The scene is not changed. at=<model time or date>: the picture (or with check=true the check of what the run's views show: items not drawn, outside their element, floating, inside each other, piled above their station; members off their way or inside an element; loads away from their carrier — a train's trailers coupled one behind the other are carried —; a part fitted to an item poking out of it) at that moment of the run — it enters Play if needed and returns at once; until= checks the views every 'every' up to that time, also between samples (an item leaving before one that came in earlier, items standing still while their pace moves them on), and answers each problem with when it was first seen, and the frame rate over the span (frames: average and worst frame time, members and items drawn). When the run draws people, 'people' counts per element / team and overall: in an obstacle (walk grid, else walls), piles (at rest closer than 0.4 m), items stacked without a carrier, off their element's places and overflow, pose mismatches, jumps between frames, items at a stand-in model. Then simulean_capture wait=50 for the answer; cancel=true stops it.

| Argument | Type | Default | |
|---|---|---|---|
| `objects` | string | — | Objects to frame 'A;B' (names or paths; empty = the whole model; all = the whole model, each element checked as a target). With shot= or view=: the objects the check reports on, from that framing. |
| `elevation` | float | `40` | Degrees above the horizon (90 = from above). |
| `azimuth` | float | `30` | Compass direction the camera looks along (0 = +Z, 90 = +X). |
| `distance` | float | `0` | Distance from the centre (0 = fit the targets). |
| `fov` | float | `40` | Vertical field of view in degrees. |
| `shot` | string | — | A shot of the scene's Recorder instead (its name): its framing at its start, its views switched as in a take (put back after); all = a contact sheet of every shot. |
| `width` | int | `960` | Image width in pixels. |
| `height` | int | `540` | Image height in pixels. |
| `path` | string | — | PNG file (absolute, or relative to the project; .png added; its folder made; empty = Recordings/Captures/capture_<time>.png). |
| `connections` | string | — | Connections drawn: groups comma-separated (flow, lists, resources, locations, network, downtimes, logic), all or none (empty = flow,lists,network, but none for a Recorder shot or shot=all — a shot as the take shows it; none = a clean picture, without the markers' labelled discs too; the answer's overlay says what was drawn). resources = every use of a team: process (and its requirements' teams), setup crew, transport and a downtime's repair crew. |
| `size` | string | — | thumb \| small \| full = 320 × 180, 960 × 540 or 1920 × 1080, instead of width / height (shot=all: each tile, default thumb). |
| `check` | bool | `false` | Render nothing: the visibility check of the framing — each target in the frame or not, hidden or not (and by what), the camera below the floor or inside an object; only the problems. |
| `detail` | string | — | check: full = every target's frame (whole / part / out), share of the picture and rays blocked; with at=, every view problem with its kind and severity and the rows of the check. |
| `at` | string | — | A model time (a number in the model's time unit, which the answer names) or a calendar date (2026-03-02 08:00): the picture, or with check=true the view check, at that moment of the run. Enters Play when the editor is not in it and returns at once: read the answer with wait=. objects= frames those objects (a picture) or limits the check. |
| `until` | string | — | With at=: check the views from at to this model time or date (no picture), every 'every'; each problem answered with when it was first seen and in how many samples; 'frames' gives the frame rate meanwhile (frames, average and worst frame time, the most members and items drawn, the Game view's size); 'people' the people figures summed over the samples (detail=full: every element and team). |
| `every` | double | `0` | With until=: the model time between two samples (0 = the span in 20 steps; at most 200 samples). |
| `exitPlay` | bool | `true` | With at=: leave Play when the job is done, if it entered Play (false = the run stays paused at the moment, for simulean_model section=view, until cancel=true). |
| `wait` | double | `-1` | The at= job's answer: seconds to wait for it (0 = its status now; at most 55); with at= the call waits this long after starting it. -1 = no job status (a capture now). |
| `cancel` | bool | `false` | Stop the at= job (and leave Play if it entered it). |
| `view` | string | — | A camera view of simulean_view instead (its name): its framing, checked for the view's own objects (or objects=). |
| `screen` | bool | `false` | The Game view as the user sees it in Play — the runtime HUD, the badges and every screen overlay (a camera picture has none of them): the run under way, or paused at a moment by at=… exitPlay=false first. width / size scale it, the height follows the Game view's proportions; not with at= in the same call. |
| `views` | string | — | Optional views switched for this picture only, put back after it: 'Footfall Map' shown, '-Element Label' (or 'Name=off') hidden, separated by ';' — a view by its Library name or component type. A view that draws only in a run (a heat map) needs at=. |

### `simulean_view`

The scene camera's views — the Camera Controller's keys 1–9 and the reset view (key R). With a view name: set it, framed as simulean_capture frames (the named objects, or the whole model, seen from an elevation and azimuth at the distance that fits them; an existing view given only angles is framed again on its own objects at them), or show it when nothing else is given; initial makes it the reset view, apply=main puts the main camera there now, index reorders (0–8 = keys 1–9), remove removes it. Without a name: the list (initial=true with framing sets only the reset view). Answers the problems of the view set (a target out of the frame or hidden, the camera below the floor or inside an object) or one clean line, then a row per view: key, camera position, angles, what it frames. Undoable as one step; a scene without a Camera Controller gets one on its main camera (nothing else).

| Argument | Type | Default | |
|---|---|---|---|
| `view` | string | — | The view's name (set when new or when framing is given, shown otherwise; empty = list the views). |
| `objects` | string | — | Objects the view frames 'A;B' (names or paths; kept by the view and framed again when its angles change; empty = the view's own, else the whole model; all = the whole model). |
| `elevation` | string | — | Degrees above the horizon, within the controller's pitch limits (5–89 by default; empty = 40, or the view's). |
| `azimuth` | string | — | Compass direction the camera looks along (0 = +Z, 90 = +X; empty = 30, or the view's). |
| `distance` | string | — | Metres from the framed centre (empty or 0 = fit the objects at the view's angles). |
| `fov` | string | — | Vertical field of view of the scene camera in degrees — one for every view (empty = the camera's). |
| `index` | string | — | Position in the list, 0–8 = keys 1–9 (empty = keep / append). |
| `initial` | bool | `false` | Also make it the reset view (key R): the camera's pose in the scene. |
| `apply` | string | — | main = put the main camera at the view now (outside Play this is also the reset view). |
| `remove` | bool | `false` | Remove the view. |
| `detail` | string | — | full = every view's pivot and distance, and every target of the check (frame, share of the picture, rays blocked). |

### `simulean_record_shot`

Add or change shots of the scene's Recorder (one is placed when there is none): framing fixed (position/rotation, or fromView = the Scene view's camera), element (target seen from distance/elevation/azimuth: follows the layout), orbit (the same, turning orbit degrees), pose (a placed GameObject) or track (follow = a team member or item@Element followed in the run from distance/elevation/azimuth; object = its stand-in before it exists); seconds; glide (a smooth curve from the previous shot); caption title / subtitle; the shot's HUD (hud = a preset or none, kpis shown first, charts = trend charts, focus = the elements it is about; views = optional views switched for the shot only). Empty arguments keep the shot's values (a single space clears a text). shots = many in one call (records with the same fields; replace=true replaces the whole list), auto=tour = a tour built from the model (overview, its areas in flow order, an orbit of focus, back to the overview; it replaces the shots). All or nothing, one undo step. Every answer leads with the shot check — problems (a take refuses them: a target out of the frame or hidden, the camera below the floor or inside an object, a caption placeholder that does not resolve) and warnings (partly out, half hidden, a glide or orbit too fast) — then one row per shot; without 'shot': the list; check=true: only the check.

| Argument | Type | Default | |
|---|---|---|---|
| `shot` | string | — | Shot name: changed when it exists, added otherwise; empty = list the shots. |
| `framing` | string | — | fixed \| pose \| element \| orbit \| track (empty = element when an object is given, track when follow is, else unchanged / fixed). |
| `object` | string | — | Element / orbit: the framed GameObject (name or path). |
| `distance` | string | — | Element / orbit: metres from the framed point. |
| `elevation` | string | — | Element / orbit: degrees above the horizon. |
| `azimuth` | string | — | Element / orbit: compass direction the camera looks along (degrees, 0 = +Z, 90 = +X). |
| `orbit` | string | — | Orbit: degrees turned during the shot (given with an object, the shot is an orbit). |
| `lookHeight` | string | — | Element / orbit: framed point's height above the element (m). |
| `position` | string | — | Fixed: camera position 'x,y,z'. |
| `rotation` | string | — | Fixed: camera rotation 'x,y,z' (Euler degrees). |
| `pose` | string | — | Pose: the GameObject whose position and rotation the camera takes. |
| `fromView` | bool | `false` | Take the Scene view's camera: a fixed shot, or with a target its angle and distance. |
| `seconds` | string | — | Length in seconds of video (auto=tour: of the whole tour, default 30). |
| `glide` | string | — | true = glide from the previous shot, false = cut. |
| `glideSeconds` | string | — | Seconds of the glide (0 = the whole shot). |
| `fov` | string | — | Field of view (0 = the recorder's). |
| `clockSpeed` | string | — | The clock's speed while the shot lasts, in model time units per second of video (0 = the take's speed or its Speed Profile's). |
| `title` | string | — | Caption title (placeholders {content:Element}, {input:Element}, {output:Element}, {time}, {shot}). |
| `subtitle` | string | — | Caption subtitle. |
| `hud` | string | — | The shot's HUD: a preset (Standard, Minimal, Analyst, Presentation; empty = the Recorder's) or none (a clean picture). |
| `kpis` | string | — | KPI names or metric paths shown first in the shot's tiles 'oee;Exit.output' (empty = the HUD's pins). |
| `charts` | string | — | Charts of the shot, bottom right: KPI names or metric paths 'oee;Oven.content' (the clock's Series Interval sets the step), or the Dashboard's charts by name (a Gantt needs recordTimeline). |
| `index` | string | — | Position in the list (0 = first) to insert or move the shot to; empty = keep / append. |
| `remove` | bool | `false` | Remove the shot. |
| `recorder` | string | — | The Recorder (name or path; empty = the scene's). |
| `shots` | string | — | Many shots in one call: a JSON array of records with the fields of one shot, e.g. [{"shot": "Overview", "framing": "fixed", "position": "0,30,-20", "rotation": "45,0,0", "seconds": 5}, {"shot": "Press", "object": "Press", "distance": 8, "glide": true, "title": "Press: {content:Press} parts"}]. Each record adds or changes its shot by name (remove / index as for one shot); all are checked before anything changes. |
| `replace` | bool | `false` | With shots: the records become the whole list (the other shots are removed); a record naming a shot of the list before starts from that shot's fields and changes only those it gives. |
| `auto` | string | — | tour = replace the shots with a tour of the model: an overview, its areas in flow order, an orbit of the focus element, back to the overview (seconds = its length, default 30; objects = a part of the model). |
| `focus` | string | — | With shot: the elements the shot is about 'A;B' (their badges ringed and named, the others dimmed). auto=tour: the element the tour orbits (empty = the one with the most connections, the furthest along the flow on a tie). |
| `objects` | string | — | With shot: the objects the shot frames together 'A;B', or all (every element: the whole model) — an element shot of all of them, looking at their middle; distance fitted unless given. auto=tour: only these objects (empty = every element of the scene). |
| `check` | bool | `false` | Only the shot check: per shot the target in the frame or not, hidden or not (by what), the camera below the floor or inside an object, its speed against the limits, the captions' placeholders; changes nothing. |
| `detail` | string | — | full = every shot's camera, angles and speeds, and the check's targets. |
| `follow` | string | — | Track: what the camera follows in the run — a team member by name ('Robots 3') or item@Element (the first item inside that element, followed through the model until it leaves); object = the stand-in framed before it exists (e.g. the member's home node). |
| `views` | string | — | Optional views switched for this shot only, put back after it: 'Congestion Heat Map' shown, '-Element Label' (or 'Name=off') hidden, separated by ';' — a view by its Library name or component type. |
| `fit` | bool | `false` | Lengthen every glide (and orbit) that moves or turns too fast to the time it needs — within its shot when it fits, else the shot — after the edit, or alone on the list as it is; the answer says what changed. |

### `simulean_record_start`

Record a video of the scene in Play with its Recorder: the shots are checked first and the take refused when one would spoil it (a target out of the frame or hidden, the camera below the floor or inside an object, a caption placeholder that does not resolve; force=true records anyway; warnings are answered). Then the clock is driven to the start date and the shots are rendered at a fixed frame rate with their captions into an MP4 (Unity's encoder: nothing to install); Play ends with the take. Returns at once: poll simulean_record_status. The settings given apply to this take only. A refused take leaves the editor on the scene that was open. Answer: status 'starting', scene, recorder, the take as it will be recorded — seconds, fps, width × height (even), frames, startAt —, output (the folder the take's own folder <scene>_<time> is made in; that folder and the MP4's path come with simulean_record_status), then forced (the problems recorded anyway) and warnings.

| Argument | Type | Default | |
|---|---|---|---|
| `scene` | string | — | Scene to open (asset path or name; empty = the open one). Modified scenes must be saved first. |
| `startAt` | string | — | The first frame's model time (a number, in the clock's unit: 14400) or model date ('2025-03-11 08:50', the clock needs a start date); empty = the recorder's. |
| `seconds` | float | `0` | Video length (0 = the shots' total; given, the shots are stretched to it). |
| `fps` | int | `0` | Frames per second (0 = the recorder's). |
| `width` | int | `0` | Frame width (0 = the recorder's). |
| `height` | int | `0` | Frame height (0 = the recorder's). |
| `exitPlay` | bool | `true` | Leave Play when the take ends. |
| `recorder` | string | — | The Recorder (name or path; empty = the scene's). |
| `quality` | string | — | Standard \| High \| Maximum (empty = the recorder's): the MP4's bitrate by the frame size and rate. |
| `bitrateMbps` | float | `0` | MP4 bitrate in Mbps (0 = by the quality). |
| `force` | bool | `false` | Record even when the shot check finds problems (they are answered as 'forced'). |

### `simulean_record_status`

The take of simulean_record_start: 'starting', 'approaching' (the clock driven to the start date), 'recording' (frames / in all), then 'completed' with the MP4's path, 'failed' or 'stopped'. cancel=true ends Play (the video so far is kept); wait=s answers as soon as the take ends (at most 55 s).

| Argument | Type | Default | |
|---|---|---|---|
| `cancel` | bool | `false` | Stop the take. |
| `wait` | double | `0` | Seconds to wait for the job to end (0 = answer at once; at most 55): the answer comes as soon as it ends, so poll with wait instead of sleeping. |

## Tests

### `simulean_test`

Start the SimuLean EditMode tests (SimuLeanTestRunner; filter = part of a test name, empty = all); poll simulean_test_status until 'completed' (or 'aborted': Unity's runner stopped mid-run, start again).

| Argument | Type | Default | |
|---|---|---|---|
| `filter` | string | — | Part of a test's full name (empty = all). |

### `simulean_test_status`

Status of the SimuLean EditMode tests started with simulean_test (JSON: status, passed, failed, failures); wait=s answers as soon as the run ends (at most 55 s).

| Argument | Type | Default | |
|---|---|---|---|
| `wait` | double | `0` | Seconds to wait for the job to end (0 = answer at once; at most 55): the answer comes as soon as it ends, so poll with wait instead of sleeping. |

## Other

### `simulean_card`

A model's card: what the model represents, the KPIs that matter, the parameters worth varying, the assumptions, plus its name, description, author, dates and the example it was copied from. No field = the whole card; field + value = set it (displayName, description, author, represents, kpis, parameters, assumptions; append=true adds the value after the field's text). Read it when you start on a model; write what you learn. scripts (the open model): its choice rules (owner, setting, Why, reads, parameters) and its decisions by rung of the ladder field / expression / query / reaction / rule. templates: the simulean_apply templates kept with it, what each made and when.

| Argument | Type | Default | |
|---|---|---|---|
| `field` | string | — | The field to set (empty = read the card). |
| `value` | string | — | Its new text (with field). |
| `model` | string | — | The model (empty = the open scene's). |
| `append` | bool | `false` | With field + value: add the value after the field's text (a new line) instead of replacing it. |

### `simulean_download_roads`

Download the roads of an area as a map file beside the model, for simulean_import_roads. From the server a person turned on (the first, if several): until then it is refused, and the answer lists the servers with the rules of their owners (a person turns one on in the editor; never do it for them). Without area it says how the download is going. It sends the server the area and the classes of road, nothing of the model. The data have a licence: file, credit and licence come in the answer, and the credit goes with whatever shows them.

| Argument | Type | Default | |
|---|---|---|---|
| `area` | string | — | A point 'latitude,longitude', a map page's link, or corners 'west,south,east,north' (empty = the state of the download). |
| `around` | float | `5` | Kilometres round the point, to each side. |
| `streets` | bool | `false` | true: streets too (up to 2500 km²); false: main roads (up to 20000 km²). |
| `tag` | string | — | The points to bring as places, 'shop' or 'amenity=hospital'. |
| `cancel` | bool | `false` | true: stops the download. |
| `wait` | int | `25` | Seconds to wait for it, at most 55. |

### `simulean_hud`

The scene's runtime HUD. No argument = what it shows: preset, model kind (auto: read from the model in Play), panels on / off, pinned KPIs and elements, theme, state dots, the bottleneck mark, the clock's KPI display records and the problems (a pin or a record naming what the model does not have); in Play also live: each KPI tile's current value, text, target and status (Good, Warn, Bad). preset (Standard, Minimal, Analyst, Presentation), kind (Auto, Basic, Manufacturing, Logistics, Service), panels 'flow=off;teams=on' (topBar, kpiStrip, flow, queues, teams, downtime, legend, charts, names, connections), pins 'oee;Exit.output' (the KPI strip's tiles, in that order; 'element:Name' pins an element), display 'oee: label=OEE format=P1 target=0.85;…' (the KPI display records, replaced; append=true adds), theme (Dark, Light), badges (None, Stations, All), bottleneck (Auto, On, Off); levers 'path: label=… min=… max=…;…' (the parameters the runtime interface lets its user change), scenarios (a JSON array of the study's scenario objects plus title, description, base), replications (a comparison's starting replications) — the answer checks each lever and scenario against the model and counts the comparison's runs. Undoable as one step.

| Argument | Type | Default | |
|---|---|---|---|
| `preset` | string | — | Standard, Minimal, Analyst or Presentation (sets the panels and the rows; pins, theme and what is drawn over the model are kept). |
| `kind` | string | — | The model kind the panels are laid out for: Auto (from the model), Basic, Manufacturing, Logistics, Service. |
| `panels` | string | — | Panels on / off: 'flow=off;teams=on' (topBar, kpiStrip, flow, queues, teams, downtime, legend, charts, names, connections). |
| `pins` | string | — | KPI names or metric paths the KPI strip shows, in that order ('oee;Exit.output'; none = chosen automatically); 'element:Name' pins an element; '-' clears. |
| `display` | string | — | KPI display records 'name: key=value …' separated by ';' (replace the clock's list; with append=true, add). |
| `append` | bool | `false` | With display, levers or scenarios: add the records instead of replacing the list (a lever of the same path, a scenario of the same name is replaced). |
| `theme` | string | — | Dark or Light. |
| `badges` | string | — | State dots over the model: None, Stations or All. |
| `bottleneck` | string | — | Mark the likely bottleneck: Auto (Manufacturing models), On, Off. |
| `levers` | string | — | Lever records separated by ';': 'path: label="…" unit=… min=… max=… step=… group=…' (a number), 'path: options=a\|b' (a choice), 'data:Table.from: options=Table\|Table_B' (a data set), 'data:Table: load=true' (a table the user may replace); path = a study factor path. Replaces the list (append=true adds); '-' clears. |
| `scenarios` | string | — | The model's named scenarios, a JSON array: [{"name": "winter", "title": "Winter peak", "description": "one line", "base": false, "data:Arrivals.from": "Arrivals_Winter", "team:Nurses.members": 9}] (every other key a factor path and its value, as simulean_run_headless scenarios). Replaces the list (append=true adds or replaces by name); '-' clears. |
| `replications` | int | `-1` | Replications a comparison of scenarios starts with (0 = 10, at most 100; -1 = unchanged). |

### `simulean_hud_interact`

The runtime HUD in Play, driven as a user drives it (simulean_hud configures it): action=state (default) answers what it shows — the workspace, the open menu, the selection and what the inspector drawer shows (its title, state and the rows of its open tab as text); select object=… selects it as a click does (an element, a team member by name, item@Element: the first item inside it; the drawer opens on it); tab name=kpis\|charts\|detail opens that tab of the drawer; menu name=views\|customize\|kpis\|run\|seed\|help opens that top-bar menu; workspace name=run\|data\|experiment\|results; close closes the menus and the selection. See it with simulean_capture screen=true. Needs Play (simulean_capture at=… exitPlay=false pauses the run at a moment).

| Argument | Type | Default | |
|---|---|---|---|
| `action` | string | `"state"` | state (default) \| select \| tab \| menu \| workspace \| close. |
| `object` | string | — | select: the object (a name or path; a team member by its name, e.g. 'Robots 3'; item@Element = the first item inside that element). |
| `name` | string | — | tab: kpis, charts or detail; menu: views, customize, kpis, run, seed or help; workspace: run, data, experiment or results. |

### `simulean_layout`

Several layouts of the open scene's model, kept beside it (Layouts/<scene>/<name>.json) as the edits that make them from the scene as saved, the base. action: list (default: each with whether it still fits the base, fits (null: only opening it tells), and why not; with name: that layout's edits), save (name + operations: the edits are tried on the base, the walk grids and filled matrices follow, and the answer says what moved, what changes in the simulated model and the problems the base does not have; the scene is left as it was saved — nothing to undo; append=true adds the edits to the layout's; validateOnly=true writes nothing), open (the scene shows the layout, in place of the one shown when that has no unsaved change; its file is not saved meanwhile. Change it with any command, then save without operations keeps it), base (back to the scene as saved), diff (name against the base, or against another layout with compareTo), delete. It needs the scene saved.

| Argument | Type | Default | |
|---|---|---|---|
| `action` | string | `"list"` | list \| save \| open \| base \| diff \| delete. |
| `name` | string | — | The layout (save: a new one, or one to replace; letters, digits, spaces, _ and -, a letter or digit first, at most 64, not 'base'). |
| `operations` | string | — | save: the edits, a JSON array as simulean_apply takes, from the base (not from another layout). Empty with a layout open: what the scene shows. |
| `append` | bool | `false` | save: add the operations after the ones the layout has. |
| `compareTo` | string | — | diff: the layout to compare with (empty or base = the base). |
| `value` | string | — | save: a note kept with the layout. |
| `validateOnly` | bool | `false` | save: try it and answer the same, without writing the layout. |
| `force` | bool | `false` | base: go back even when the model was changed after the layout was opened (those changes are lost). save: replace a layout that keeps changes made by hand. |
| `detail` | string | — | full: every difference (default: the first ones and the count). |

### `simulean_map_buildings`

Raise the buildings of a map as simple volumes round the places of the network simulean_import_roads made (or in an area), so the plants and shops are seen where they are; only drawn, no result changes. From OpenStreetMap by a server a person turned on (refused until then: never turn one on for them), or a file of theirs (outlines: GeoJSON, .osm). It looks first: when some buildings do not say their height, or there are very many, it answers raised=false with questions and what is proposed; show them to the person and call again with answers, or assume=true when they agree. A download goes on in the background: call again the same for its state. The server gets the area, or the points of the places and the distance.

| Argument | Type | Default | |
|---|---|---|---|
| `file` | string | — | A file of buildings: absolute, or relative to the project (empty = a server's). |
| `area` | string | — | Where: a point 'latitude,longitude', a map page's link, or corners 'west,south,east,north' (empty = round each place; with a file, all of it). |
| `around` | float | `-1` | Kilometres round each place or the point (-1 = 0.3). |
| `answers` | string | — | As JSON: {"height":7,"heights":{"industrial":10}} in metres for those that do not say it, all or by kind; spread (0.25: each up to a quarter more or less, so a street is not all alike); heightProperty or floorsProperty, what the data call it. |
| `assume` | bool | `false` | true: the person agrees with what an earlier call proposed. |
| `object` | string | — | The Transport Network with the roads (empty = the scene's). |
| `cancel` | bool | `false` | true: stops the download. |
| `wait` | int | `25` | Seconds to wait for it, at most 55. |

### `simulean_map_picture`

Lay the picture of a map (an aerial photo, a street map) under the roads simulean_import_roads made, in its place and at their scale, so the scene is read as a map; only drawn, no result changes. One picture covers everything: on a large map, around= then lays sharper ones over it round the places. From a server a person turned on (until then it is refused, with the servers and the rules of their owners: never turn one on for them), or a picture file of theirs. A download goes on in the background: call again the same for its state. What was downloaded before is laid at once, so changing between two is free. The pictures lie beside the model; name their credit where they are shown.

| Argument | Type | Default | |
|---|---|---|---|
| `picture` | string | — | A PNG or JPEG file of one's own, or part of the name of a server turned on, 'photo' or 'street' (empty = the first turned on). |
| `area` | string | — | The rectangle, 'west,south,east,north' in degrees: what the file covers (empty = its world file, .pgw or .jgw, says it), or what to ask for (empty = that of the roads). |
| `around` | float | `0` | Over 0: finer pictures with so many kilometres round each place, over the map there is (at most 12; 1 km = 1 m a pixel). |
| `object` | string | — | The Transport Network with the roads (empty = the scene's). |
| `cancel` | bool | `false` | true: stops the download. |
| `wait` | int | `25` | Seconds to wait for it, at most 55. |

### `simulean_models`

The project's models (one folder each under the models folder: scene, model card, data) and the example scenes. action: list (default: the examples, then the models, a line each; detail=full: the whole description, the scene and the copies), new (a folder of that name that holds no model yet, e.g. its data, is used as it is), open, duplicate, rename, copy_example (an example is never opened itself: it is copied into a new model, whose card names it, with its own copies of the example folder's assets — never written back over the example), save (the open model, when these commands created or opened it in this editor session; never an example or another scene), discard (the open model as it was last saved: its unsaved changes are lost; only a model save would save), delete (a model that new, duplicate, copy_example or import made in this editor session and nobody else has touched since, to the system's trash; any other is refused), neutral (back to the project's neutral scene when done). export (a copy of the model, as it is saved, in one .simulean file, to send it), import (such a file as a new model with the name of the file; one that brings code is for a person to open), An example's maintainer opens the example itself with action=open example=<name> maintain=true; save then saves it in place (only an example opened so in this editor session). Opening refuses while a scene has unsaved changes.

| Argument | Type | Default | |
|---|---|---|---|
| `action` | string | `"list"` | list \| new \| open \| duplicate \| rename \| copy_example \| export \| import \| save \| discard (the open model back to its last save; the unsaved changes are lost) \| delete (one that these commands made, closed) \| neutral (open the project's neutral scene, alone, to leave the editor clean; refused while a scene has unsaved changes). |
| `model` | string | — | The model (new: its name; open / duplicate / rename / delete: an existing model's name; save: empty = the open one, else it must be the open one). |
| `newName` | string | — | duplicate / rename / copy_example: the new name (duplicate, copy_example: empty = a free numbered name). |
| `example` | string | — | copy_example: the example (its name, as list gives it, or its scene path); open with maintain=true: the example opened itself. |
| `open` | bool | `true` | new / duplicate / copy_example: open the model afterwards. |
| `timeUnit` | string | — | new: the model's time unit — s (the default), min, h, d, or the seconds per unit (e.g. 60). Every time of the model (delays, horizon, warm-up) is in it. |
| `horizon` | double | `-1` | new: the run length (the clock's maxTime) in that unit (-1 = the clock's default; the answer gives it). |
| `seed` | int | `-1` | new: a fixed model seed (the clock's seed mode Fixed with this seed: every run of the scene is reproducible; -1 = a new seed each run, the default). |
| `warmup` | double | `-1` | new: the warm-up in the model's time unit (statistics are reset then; -1 = none). |
| `maintain` | bool | `false` | open with example=: open the example scene itself, to maintain it (its changes are the repository's example: save writes them in place). Default false: an example is copied (copy_example), never opened. |
| `detail` | string | — | list: 'summary' (the default) or 'full'. |
| `file` | string | — | export: the .simulean file to write (never over another); import: the one to bring in. Absolute, or relative to the project. |

### `simulean_packs`

The content packs (a sector's or a module's models, prefabs and example scenes, installed apart from SimuLean itself): by default each pack's state — installed, not installed, update available — with its version, the size of its download and its example scenes ('needs': the other packs an example takes models from). action=install pack=<name> downloads the pack's archive from the release of the project's SimuLean version, checks it and installs it (an update replaces the pack's folder): it answers at once and the install goes on beside the editor — ask simulean_packs again, its 'install' says running, installed or failed and why; action=remove pack=<name> moves its folder to the system's bin. A pack that is not installed still lists its entries in simulean_types; its presets are refused by simulean_add_element until it is installed.

| Argument | Type | Default | |
|---|---|---|---|
| `action` | string | — | list (default), install or remove. |
| `pack` | string | — | With install / remove: the pack (Continuous, Automotive, Healthcare, Shipbuilding, Ports, Roads, Airport, Education, Showcases). |
| `path` | string | — | With install: a folder (or a file:// / http(s):// address) that holds the release's archives, or one archive file downloaded by hand, instead of the release on the web; it is checked the same way. |

### `simulean_reorder`

Put the Next Elements of an element in a new order (the order routing by index reads: round robin, probability weights, an expression's output number): 'next' lists the same elements, ';'-separated, in their new order. Undoable.

| Argument | Type | Default | |
|---|---|---|---|
| `object` | string | required | The element whose Next Elements are reordered (name or path). |
| `next` | string | required | Its Next Elements in their new order, e.g. 'Line B;Line A' (every one of them, each once). |

### `simulean_rule_check`

Check a choice rule: found after the last compile, its site, the contract scan (no static state, no System.Random, threads or I/O), its parameters, source hash and Why; with object, the element / team that uses it in the scene's model: the model builds with it, and a run of horizon (-1 = the model's) twice with one seed makes the same decisions (counted).

| Argument | Type | Default | |
|---|---|---|---|
| `name` | string | — | The rule's class name. |
| `object` | string | — | An element / team using it (empty = the rule alone). |
| `horizon` | double | `-1` | The check run's length (-1 = the model's). |
| `seed` | int | `-1` | The check run's seed (-1 = 1). |

### `simulean_rule_new`

Write a choice rule from a template: kind routing (scores each next element), release (scores each item a Queue holds), dispatch (scores each pending request of a team) or assignment (scores each pair of a request and a free member in a team's batch); name = its class name; why = the declarative form tried first (BestScore expression, offerSort, a request order, a reaction) and why it is not enough — refused without it. Writes Assets/SimuLean.UserLogic/<name>.cs and starts a recompile: edit its Score, then simulean_rule_check.

| Argument | Type | Default | |
|---|---|---|---|
| `kind` | string | — | The site: routing, release, dispatch or assignment. |
| `name` | string | — | The rule's class name (a C# identifier, e.g. NearestFreeCell). |
| `why` | string | — | The declarative form tried first and why it is not enough (required). |

### `simulean_rule_show`

Show a choice rule: its site, label, Why, declared reads, parameters (type, default, range; catalog keys <Element>.rule.<Field>), source file and hash, and the elements / teams of the scene's model that use it with their parameter values. Empty name = every rule, and the planners a team's planner can name (the classes, and the programs registered on this computer).

| Argument | Type | Default | |
|---|---|---|---|
| `name` | string | — | The class name of a rule or a planner, or a registered planner's name (empty = list them all). |
