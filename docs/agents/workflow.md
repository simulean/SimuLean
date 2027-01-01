# Modelling with SimuLean: the workflow

The core an agent reads before the first call: the loop, the argument vocabulary, the build format, the run settings,
the metrics grammar and the traps that cost retries. Then read **only the topic modules the task needs** (index below).
Arguments in full: [commands.md](commands.md); errors: [errors.md](errors.md). Calls are written `command arg=value …`.

## Topic index

| Modelling … | Read |
|---|---|
| teams (operators, vehicles, cranes), travel and home nodes, request order and priority, preemption, two-team jobs, wait limits, token pools, downtimes, shifts, repair crews, member breakdowns, roads of a real map (`simulean_import_roads`) | [topics/resources.md](topics/resources.md) |
| a warehouse or line supply: storage racks and lanes, stock lists and pulls, pick faces, replenishment, packing, goods-to-person picking with shelf-lifting robots, milk runs and empties, line-side unpacking, conveyor lines (corners, junctions, the joint check) | [topics/warehouse.md](topics/warehouse.md) |
| decisions: routing by a rule, admission, release order, gates, reactions, item looks, C# choice rules (the escalation ladder) | [topics/logic.md](topics/logic.md) |
| sequence-dependent setups, data tables, arrivals from a schedule, a database, distributions fitted to data | [topics/setup-and-data.md](topics/setup-and-data.md) |
| replaying a recorded history through the model (each job's real start, station and crew) and forecasting from now: the backward / forward mode | [topics/history.md](topics/history.md) |
| presenting the model — only when the brief asks for it: camera views, a picture, a demo video, all checked as text | [topics/present.md](topics/present.md) |

## The loop

1. **Orient** — an existing scene: `simulean_model` (one answer, all by name; `info` is the model card); its decisions:
   `simulean_model section=logic`. An empty project: `simulean_types` (the Core entries, one line per other pack;
   `pack=Intralogistics`, `pack=all`; every entry has a `pack` and a `role`, its section of the Library). A pack marked *not installed* lacks its content
   (models, example scenes): its presets are refused and the examples that use it (`missingPacks` in `simulean_models`) are drawn incomplete until `simulean_packs action=install pack=<Pack>` — an explicit
   download, so run it only when the brief needs that pack; its bare element types still place. Never edit an example scene: copy it
   (`simulean_models action=copy_example example=…`) or start one (`simulean_models action=new model=… timeUnit=min`).
   A copy has its own copies of the example's assets: never write it back over the example — the example's maintainer
   edits it in place (`simulean_models action=open example=… maintain=true`, then `action=save`).
2. **Build** — `simulean_apply` with the whole list of edits (below), `simulean_repeat` for repeated cells.
3. **Check** — `simulean_validate factors=… metrics=…`: builds without running, echoes the run `settings`, lists every
   error and warning with "did you mean". Fix them all before the first run.
4. **Run** — a short `simulean_run_headless` with `metrics`; read `settings` and `endReasons` (`{"Horizon": 3}`: how
   many runs ended for each reason; `deadlocked` / `stalled` count the runs that did) first.
5. **Diagnose** — a stall or deadlock: `simulean_diagnose`.
6. **Study / optimise** — one call per study (`factors`, `scenarios`, `where`, `derived`, `replications`).
7. **Results / present** — `simulean_results`; views, pictures and videos only when asked: [topics/present.md](topics/present.md).
8. **Save** — `simulean_models action=save` (the open model; only one these commands created or opened in this editor
   session — never the editor's generic scene save or `eval`, which would also save a user's or an example scene).
   `action=discard` takes that model back to its last save, for a trial that is not to stay.

| Need | Call |
|---|---|
| A type's fields, list-item fields, notes (`help`), catalog keys | `simulean_types type=Queue,MultiServer` (any spelling: `multi server`; `fields=processBy` one group; `detail=full` one type per call; both add the inspector's tooltips under `tips`; one type's answer over ~40 KB comes a page at a time — follow `page.next`) |
| An object's current values | `simulean_params object=Buffer` (a list's items are cut short in its one line: `fields=stations[3]` one item whole, `fields=stations[3].vehicleSocket` one field) |
| The names the commands use; the model card | `simulean_vocabulary` (an index of its sections; `section=paths,statistics`, `section=arguments.study`); `simulean_card` (`field=kpis value=…` writes) |

`simulean_model` is compact: empty texts and the scene's automatic points are left out, a long or generated list (a
rack's lanes) is one line per field (`lanes[*].capacity`); `detail=full` lists every value. A large model's answer (over ~40 KB) comes a
page at a time: `page.holds` says what this page has, `page.contents` every section's parts, `page.next` the call
for the rest (`offset=`) — read until a page has no `next`, or ask one object (`object=`).

## Build

Elements connected by their **Next Elements** (`simulean_connect from=A to=B`). Names are unique; name objects so a
study path reads well (`Welding.capacity`). Every answer carries `errors` and `warnings`: read them.
**An argument that a command does not have is dropped without a word** (by Unity's pipeline, before the command sees it):
`simulean_diagnose horizon=500` runs to the model's own horizon, its argument is `until`. Take the names from [commands.md](commands.md).
Conveyor lanes that meet: `simulean_connect` joins them and adds a corner or side Transfer where one is needed
(*Laying conveyors*, [warehouse](topics/warehouse.md)); a lane with corners is one shaped lane
(`simulean_add_element type=Conveyor route=`) — never place corner pieces by hand (`laneWidth=0.56` sets the tote width).
**Items cross a connection in no time, however far apart the two conveyors stand:** a line is laid only when
`simulean_model section=conveyors` reports no problem. `piece=none` joins the flow, not the belts.

**Many edits, one call** — `simulean_apply operations=[…]`: `add`, `set`, `connect`, `disconnect`, `reorder`, `remove`,
`rename`, `move`, `add_team`, `place_model`, `load_table`, `invoke`, `repeat`, `each`; all or nothing; every bad operation is named at once; `validateOnly=true`
checks only. **Operations run in list order:** add an object (`add`, `add_team`) before a `set` that names it. The
answer is a summary (operations per kind, objects `created`, racks `rebuilt`, tools `placed`, warnings); `detail=full`
gives one result per operation. A List, Downtime or Reaction added without `x` / `z` goes beside the model (a row behind
it, +Z, `placed`): its place does not change a run, only the picture. A team added without `x` / `z` is placed once the
whole list stands, in front of the model (−Z, `teamsPlaced`).

**Several fields at once:** `{"op": "add", …, "set": {"capacity": 5, "gated": true}}`; a list of objects, such as a
reaction's `actions`, is given whole. **Many alike** (stations, bays, positions, tracks, their reactions): the operation
`each` writes them once, from a table — read [Building in series](topics/series.md) before the third copy.

**Moving** — `simulean_move object=… x=… z=…` (or the `move` operation) moves an element, a team, a tool, or a room or a preset's group with what it
holds; the answer gives `from`, `at`, the footprints it now `overlaps` and, when the place enters a run, the warning
`travel distances changed`: an element a Straight or Grid team serves, or that items walk to or from on a grid (no location node), such a team without a home node,
a transport node (its tracks' lengths). `y=` sets its height too (alone: straight up or down). Undoable.

```json
[{"op": "add", "type": "Source", "name": "Src"},
 {"op": "add", "type": "Queue", "name": "Buf", "x": 4},
 {"op": "add", "type": "MultiServer", "name": "Srv", "x": 8},
 {"op": "add", "type": "Sink", "name": "Exit", "x": 12},
 {"op": "set", "object": "Src", "key": "mode", "value": "InterArrival"},
 {"op": "set", "object": "Src", "key": "interArrivalDistribution", "value": "ExponentialMean~5"},
 {"op": "set", "object": "Srv", "key": "delayStrategy", "value": "Triangular~3~4~6"},
 {"op": "connect", "from": "Src", "to": "Buf"},
 {"op": "connect", "from": "Buf", "to": "Srv"},
 {"op": "connect", "from": "Srv", "to": "Exit"}]
```

- **Spacing by the footprints:** a Queue's pad is 3 × 3 m, a Source / Sink 1.2 × 1, a Multi-Server 1.3 × 0.9: centres
  about 4 m apart along the flow (`x`), rows 6–7 m apart. Each answer gives the size on the floor — `simulean_model`
  `at` / `size` [x, z], `simulean_add_element` `size`, `simulean_apply` `sizes` and `overlaps`, a rack's built extent in
  `rebuilt` — and `simulean_validate` names overlapping footprints in `info`. **A Conveyor's `x` / `z` is its exit:** the bed
  goes back from there by its length, along its own −X; `route=` lays it from its first point to its last instead.
- **A distribution is one text:** `Triangular~min~mode~max`, `Uniform~a~b`, `Normal~mean~sd`, `Expression~item.t * 2`,
  `Gamma~shape~scale` (mean shape × scale), `LogNormal~mu~sigma` (of ln x: mean e^(mu + sigma²/2)),
  `Weibull~shape~scale`, `Discrete~1:0.6~2:0.3~5:0.1` (values with their weights — a lot size, a rounded time; a value
  alone weighs 1; `simulean_fit` answers the data's own as `discrete` when it has at most 20 distinct values), or a
  number (a constant); `simulean_fit` writes any fitted family with `into`. **A new station's
  process time (`delayStrategy`) is `Constant~5` until set.** **The exponential has two forms:** `Exponential~x` takes a
  **rate** (`Exponential~0.2` = a mean of 5), `ExponentialMean~x` a **mean** (`ExponentialMean~5`, as in the example
  above): a mean of 5 written `Exponential~5` is a mean of 0.2. The scene stores the mean as its rate, so
  `simulean_params` shows `Exponential~0.2`; `simulean_validate` lists each exponential's mean in `info`.
  `simulean_types` lists every type's keys.
- **Label values are expressions: text needs quotes.** `createLabels = type = 'A'` (not `type = A`, which reads a label
  `A`). A list value splits at the commas outside parentheses and quotes:
  `exitLabels = mix = pick(0.7, 'std', 0.3, 'rush'), due = now() + 480`.
- **A list's places count.** An empty item of a list of texts stays empty at its place (`chuteConditions = ,,a,b`: the
  first two chutes without a condition); in a list of numbers or objects it is refused. One item alone: `kpis[0]`.
- **`item.id` is not unique in the model:** each source, and each element that copies or splits items, numbers its own from 1.
  To match the same item in two places (an image and its bag, a list and a belt), give it a key of its own when it is
  created: `createLabels = key = item.id` in one source, `key = 1000000 + item.id` in the next.
- **A pull's or an order's condition calculates its right side** in a list of items: `item.due <= now()`,
  `item.due >= item.limit + 5`; a text goes in quotes.
- **A new Source sets `prio = 0`** (`createLabels`); replace or clear it as needed.
- **Source arrivals (`mode`):** `InterArrival` — the first item at t = the first draw (not at 0), then one per drawn
  interval (`itemsPerArrival` = a batch per arrival); `Schedule` — a table's rows at their `Time`, `Q` items each (`simulean_load_table`, columns `Time`, `Name`,
  `Q`, labels); `RateTable` — random arrivals (Poisson) whose rate changes by period: `ratePeriods[i].start` /
  `ratePeriods[i].rate` (per model time unit) / `ratePeriods[i].labels`, or a table with the columns `Start`, `Rate`
  (`Name`, labels) loaded by `simulean_load_table` (a table with `Start` and `Rate` and no `Time` sets the mode). Before
  the first start the rate is 0; after the last start its rate holds to the end — **end with rate 0 to close the door**:
  no arrival comes after it, so a run with `stopWhenEmpty` ends at the last exit (a clinic's day). A study varies
  `Src.ratePeriods[1].rate` or `Src.demandFactor` (every rate). **A full receiver:** an InterArrival / RateTable source
  holds its item (`BLOCKED`) and draws the next arrival only after it left — the arrival clock waits, so fewer items
  arrive over the horizon (for customers who wait further back, put an unlimited Queue, `capacity = 1000000`, between
  the Source and the limited one: its stay is that wait); a Schedule source keeps its timetable and its items wait in
  order (`arrivalsOnStop` is for downtimes).
- **A statistic per item:** `tallies = time_in_system = age` (each item `name = expression`, recorded as each item
  **enters**; several comma-separated); read as `Exit.tally:time_in_system:mean` (`std`, `min`, `max`, `p50`, `p90`, `p95`,
  `count`); `tallySplit = prio` splits it by a label. `age` = now − `created` (the time since the item was created, not
  since it entered this element): at a Queue's entry it is the time spent before the Queue. **Built in, no tally
  needed:** a Sink's time in system `Exit.tis_avg` (`tis_std`, `tis_min`, `tis_max`, `tis_p90`, `tis_p95`: each item's age as it
  enters the Sink, after the warm-up — a Sink's `stay_avg` is 0) and a Queue's wait percentile `Buf.stay_p90` (zero
  waits included, as its `stay_avg`). Elsewhere the stay per item: the element's `entryLabels = tin = now()` and the
  next element's `tallies = stay = now() - item.tin`; per product: `tallySplit`.
- **A user property:** `simulean_set object=Beds key=properties.beds value=3` (read as `get('Beds','beds')`).
- **Kitting / assembly (one main item + parts):** a Combiner, `inputOrder = Totes,Cartons,Bins` (the main input
  first), `requirements = 2,2` (parts per other input, in that order), `delayStrategy` the packing time; the parts
  travel inside the main item (`topics/warehouse.md` for line-side and packing variants).
- **A preset** (`simulean_types pack=Healthcare`, `pack=Manufacturing`…; a role lists across packs:
  `pack=Templates`, `pack=Stations`) is its element type with a look and
  demonstration values: set the times and capacities of your model on it (`delayStrategy`, `capacity`, a source's
  `interArrivalDistribution`); `simulean_types type=<preset>` lists its fields (of a room or a
  template: its elements and teams).
- **A preset of several elements** names its parts after itself: `simulean_add_element type="Two-Level Screening" name=L1` makes
  *L1 Machine*, *L1 Clear Bags*, *L1 To Next Check*…, in the expressions, messages and lists that name them too (`contains` lists the
  elements and teams; parts whose names do not start with the preset's get yours before their own: *North Doctors*). `simulean_move`, `simulean_rename`, `simulean_remove` and
  `simulean_repeat`, and the same operations of a list or a layout, take it whole by that name: a rename gives the new one to the parts that carry the old (`parts`) and says which keep theirs.
  A text or value that is only the group's name (`item.line == 'L1'`) is left as it is, with a warning, unless a part has exactly that name. In copies named without `{name}` (`names="Clinic {i}"`) every part gets the copy's name before its own.
  Turning a group tells the rails and the axis speeds that stay along the world's axes.
  A parent object made to tidy the scene is refused, with what it holds. An airport from its presets: `docs/guide/recipes.md`, *A baggage hall*.
- **A room preset** places a whole room as a plain group: its one element (the child to connect: *Waiting Room*,
  *Consultation*, *Majors*…), the models with their places, the kit walls with a door (bay rows open at the front), a
  floor zone, the sign and the team that serves it. Healthcare: *Small* / *Large Waiting Room* (12 / 24 seats),
  *Consultation Box*, *Triage Room*, *Majors Bay Row*, *Resus Bay*, *Imaging Room*, *Operating Theatre*, *Pre-op Bay
  Row*, *Recovery Bay Row*, *Ward Bed Row* (4 bays, 6 beds); Core: *Operator Workstation*, *Inspection Bench*. Place
  them with `simulean_add_element type=<room>` (doors to a corridor at −Z), connect the elements by the names the answer gives
  (`contains`: a second box has *Consultation (2)* and *Doctors (2)*; one team for several rooms: set `processBy.team` and
  remove the others; `simulean_move` and `simulean_remove` with the room's name
  take it whole): patients
  take the seats, couches, trolleys and beds by themselves. A team that walks on a Walk Grid into rooms needs its
  `cellSize = 0.1`. Times are hours in the healthcare rooms (the clock's unit), seconds in the Core ones.
- **A list item's field:** `actions[0].kind`, `stops[0].emptiesOrigins` (an index past the end adds an item). **Items by
  id:** in place of the index, an item's id (`laneId`, `id`, `name` or `sku`) or a pattern — `lanes[B0_S0_L0].node` one
  lane, `lanes[B0_*].node` every lane of bay 0, `lanes[B0_*|B1_*]`, `lanes[*]` every item (`*` any text, `?` one
  character); the answer gives `matched` and the `items`. **Items by a field:** `field=pattern` (an object field by
  its name, `&` between terms that must all hold): `edges[nodeA=In 1a.*].capacity`. **Taking items out:**
  `simulean_set object=Net key=edges[nodeA=In 1a.*|nodeB=In 1a.*] remove=true` (no value; the key's last index is a
  number, an id or pattern, or a field match; the answer lists `removed`, the `items` and how many are `left`; a match
  of nothing is refused). In `simulean_apply`: `{"op": "set", "object": …, "key": …, "remove": true}`.
- **A pull query is one text:** `pullQuery = sku == 'A'; qty > 0 | due desc` (conditions `;`, then `|` and the order).
- **An unlimited Queue:** there is no unlimited value (default 100, minimum 1): give a capacity no run reaches,
  `capacity = 1000000`. A run that fills a Queue left at 100 says so in `warnings` ("Queue 'Depot' reached its capacity
  100, the default value …"; a capacity of 100 set on purpose needs nothing). The model's own run-time warnings (a label read that nothing set, an unpacker given an empty
  carrier…) are in a run's `warnings` too, each cause once (`simulean_diagnose` lists one run's). A Queue's `stay_avg` counts every item that left, those that passed straight through with a stay
  of 0 included (`stay_min` 0). Stays count only the items that left: under overload read them with `content` at the
  end and `Src.state:BLOCKED` (items still inside are not in `stay_avg`).
- **Repeated cells:** build one, then `simulean_repeat group=Q1;S1 count=7 offset=0,0,6 connectFrom=Router>Q1 connectTo=S1>Exit`.
  The copies' expressions read their own members (`renamedInTexts`); other texts that still name the original are
  `warnings`. The copies join the downtimes that stop their original; `notes` (in `simulean_apply`, `warnings`) says which, and how to take a copy out. Cells not built yet, or that differ by more than a step: [`each`](topics/series.md).
- **Mistakes:** `simulean_disconnect`, `simulean_remove`, `simulean_rename`, `simulean_reorder`, `simulean_move`, list
  items out with `simulean_set … remove=true`. After a rename the expressions that read the element by its name follow
  (`renamedInTexts`). What draws random numbers (a distribution, a rate table, a random downtime) draws others under its new name, as with another
  seed, and `warnings` says so. One of several objects of one name: `Name#2` (or its path with `#2`). Component actions
  (rebuild, fill a matrix): `simulean_invoke object=… action=…`.

## Several layouts of one model

`simulean_layout` keeps layouts of the open model: each is a list of edits (as `simulean_apply`) made **from the scene as
saved**, the base. Nothing has to be undone and no copies of the model are needed.

1. Save the model (`simulean_models action=save`), its walk grids baked.
2. `simulean_layout action=save name="U-line" operations=[…]`: the answer says what moved, whether the simulated model
   differs (`modelDiffers`, `modelChanges`) and the problems the base does not have (`newProblems`); walk grids and
   filled matrices follow by themselves (`baked`, `refilled`). `validateOnly=true` tries it without keeping it;
   `append=true` adds edits to it; the same name replaces it.
3. Compare them in one study: `simulean_run_start layouts="base; U-line" metrics=… replications=10 compareTo=base` (a
   layout's name while one scenario runs it, else the scenario's). `layouts` is the first factor, crossed with `factors`; a factor or a metric of something that a
   layout does not have is `n/a` / no value there; a `where` that reads one names the layout first
   (`layout == 'base' || Dock2_capacity > 1`). A factor crossed with the layouts replaces the value that a layout sets, with a
   warning: to compare the layout as it is, leave the factor out or write `scenarios=`. Each layout takes some seconds to make before the runs start: many of them
   on a large scene go in several studies. An Experimenter's scenarios may name layouts too: `experimenter=` runs them, without `layouts`.
4. `action=diff name=… compareTo=…` compares two; `action=open` shows one, to look at, capture or change, and `action=base` goes back;
   `open` with another layout open takes its place (both refuse while there are changes not saved).

An open layout can be changed with any command, or by the user in the scene; `action=save` without `operations` keeps what the scene shows (with another
`name=`, as a new layout). The scene's own file cannot be saved meanwhile. `action=list` counts those changes apart (`byHand`); `save` with `operations`
does not replace a layout that has some without `append=true` (they stay) or `force=true` (they are lost). It also says which layouts no longer
fit the base (`fits`, `why`; null when only opening it tells). While a layout is open, `openLayout` names it in the answers of `simulean_model` and `simulean_capture`, and its runs carry its name.

A study of layouts warns of the values that a layout changes besides moving things (`Layout 'U-line': it also changes values: …`): they are part of what is
compared. Results do not follow the layouts: `simulean_results action=read changedSince=true` says which have changed since the study.

`modelDiffers` false = a run gives the base's results: nothing that moved is walked, driven or conveyed to. Distances typed
by hand and tracks of manual length do not follow a move: change them in the layout's edits too.

## Run settings — the time unit

**A new model runs in seconds.** Every time of the model (delays, arrivals, horizon, warm-up) is in its time unit, but those of a team with
`units = Physical` (vehicles, people: m/s and seconds: load times, `longestWait`, `batchPeriod`, `fillWait`; `simulean_params` says it beside each):
choose it when the model is made, `simulean_models action=new model=Line timeUnit=min horizon=480 seed=1 warmup=60`
(`seed` = the clock's Fixed seed mode with that seed, `warmup` in the model's unit; the answer echoes them), or set it on
the clock. Every time statistic (`stay_avg`, `repair_wait_avg`, `interrupted_time`, …) is in that unit too: convert with
`derived`.
`simulean_validate` and every run answer echo the effective `settings` (time unit, horizon, warm-up, end condition,
seeds): check them before reading results.

The clock is the GameObject `SimClock` (component `UnitySimClock`; `simulean_set object=SimClock key=… value=…`):
`timeUnitSeconds` (60 = minutes), `maxTime` (horizon), `warmupTime`, `startDateTime`, `seedMode` (`RandomEachRun`, the
default, or `Fixed` with `seed`), `stopAt` / `stopAtCount`, `stopWhenEmpty`, `stopWhenNoProgressFor`, `seriesInterval`.
A study's arguments override them for its runs: `horizon`, `warmup`, `noProgress`, `seed`. `stopWhenEmpty` (off by
default) ends a run only when nothing can happen any more: an InterArrival / RateTable source with arrivals to come
keeps it running (close a rate table with rate 0, or use `stopAt`); a momentarily empty model never ends it.

## Run, diagnose

- Short run: `simulean_run_headless horizon=480 replications=3 metrics=out=Exit.input;wip=Buf.content_avg` — each metric
  `{mean, halfWidth, n}` to 6 significant digits; the `model` block (end time, makespan, deadlock / stall times) only
  when a run deadlocked, stalled or ended on no progress. Without `metrics` (or with `detail=full`) every digit, the
  `model` block, every element's and resource's KPIs (an element's tallies too, `tally:cycle[late]:p95`: the names a
  metric takes; a split's 20 values with the most items, the others counted under `tallySplitsLeftOut`) and `perRun`
  (each run's seed, end reason and metric values).
- **A large study** (≈ 0.45 KB per scenario, more with `detail=full`): an answer over ~40 KB comes as `table` — the first
  25 scenarios by the first metric, mean and half-width — and `page`, which says it is cut and gives `next`, the exact
  call of the first page. Every scenario is a page away, without running again: `simulean_results action=read
  resultSet=last top=25 offset=25 sort=-out` (`sort` a metric, `-` or `desc` descending; follow `page.next` until a
  page has none); `detail=full` for every digit and every run; `simulean_results action=export formats=csv` for files.
  `simulean_run_status` takes the same `top` / `offset` / `sort`.
- Longer than ~1 minute: `simulean_run_start` (same arguments), then `simulean_run_status wait=50`. Never sleep.
- **What happened when** (to compare a run with a record of the real system, or to draw a Gantt outside SimuLean):
  `timeline=Temp/runs/timeline.csv` writes every element's and resource's state intervals (`run, scenario,
  replication, scope, name, state, start, end`), `file=Temp/runs/jobs.csv` every item's stay in each element (`run,
  scenario, replication, item, element, start, end`). The answer gives the files and their rows per scenario, never the
  rows; the paths are inside the project. `simulean_optimize_start` takes both for the best candidate's re-run.
  `compare=Data/history.csv` compares each scenario's run with a recorded history (errors of start and end, station,
  crew, order, progress) in the answer's `comparison` ([topics/history.md](topics/history.md)).
- Stall / deadlock (`endReasons`, `waiting`, `model.deadlocked`): `simulean_diagnose` — every element holding items
  (state, items, what it really waits for: a team, room downstream), each team's pending requests and members, the
  lists, the decisions involved; a loop of full elements waiting for each other is named in `notes` ("Circular wait:
  A → B → C → A"). `noProgress=T` ends a run that stopped moving beside a periodic reaction.

## Study

| Need | Argument |
|---|---|
| Factors, every combination | `factors=Buf.capacity=2|4|8;team:Welders.members=1|2` |
| Only some combinations | `where=Buf_capacity + team_Welders_members <= 8` |
| Hand-picked scenarios | `scenarios=[{"name": "base", "Buf.capacity": 4}]` — every scenario gives every factor any of them gives (the error names each one missing with the model's value to copy); one may carry its own `"replications": 10` |
| Values computed from metrics and factors | `derived=rate=out/480;profit=10*out-100*Buf_capacity` — a factor is named as in `where`, at the run's scenario level; a metric is one path, so a sum (L = Lq + Ls) is `metrics=lq=Line.content_avg;ls=Clerk.content_avg derived=L=lq+ls` |
| A statistic per label value | `metrics=tis=Exit.tally:time_in_system[*]:mean` |
| Confidence, warm-up | `confidence=0.9`, `warmup=100` (counts, stays, tallies and states restart at it) |
| Screen many factors without the full factorial | `design=fractional` (two levels per factor; `fractional:III` / `IV` / `V`, IV by default): the smallest regular 2^(k−p) of that resolution, its generators in `settings`; `design=lhs:20`: a Latin hypercube of 20 scenarios over each factor's range `min|max` (integers when both bounds are) |
| Compare scenarios on common seeds | `compareTo=base` (a scenario's name, its position `1`, or a layout's name when one scenario runs it; it needs `metrics`): every other scenario gets `paired`, per metric `{diff, halfWidth, n}` = its runs minus the reference's runs of the same seed — far tighter than two means' half-widths |
| Spread over the replications | `detail=full`: each metric also `min` / `max` (two runs or more) |

**Size first.** A study runs every combination of its factors' levels: 10 two-level factors are 1,024 scenarios, 32
are 4,294,967,296. Before you run, multiply the level counts (× replications for the runs) and say the count;
`simulean_validate` answers `scenarios` and `runs`, counted without enumerating them. A study over 10,000 scenarios or
100,000 runs is refused with its count, the factors that multiply it most and how to reduce it; raise
`maxScenarios=` / `maxRuns=` only on purpose. To screen many factors, vary one at a time (explicit `scenarios`
from a base case) or sample them (`simulean_optimize_start algorithm=random` over ranges). **A new key in a study:**
check it alone first, one key per `simulean_validate` call (`factors=Owner.key=<its current value>`): a structural key
(a name, a reference) is refused saying so; `simulean_params` lists those under `structural`.

The answer's `settings` echo what ran (horizon, warm-up, replications and seeds, `replicationsPerScenario` when the
scenarios' own counts differ); `simulean_validate` takes the same `horizon` / `replications` / `seed` to echo them before
the run. A study lists each factor's levels (`1|2|3`); a range `lo..hi` is for `simulean_optimize_start` only. The
shorthand `path=levels` splits at the first `=` outside `[…]`, so a level may hold `=` (`Exit.tallies=tis=age`) and a
`derived` expression may compare (`late=wait>=60`). A metric's name is any text (`metrics=Pick 1=Pick.output`), and the results
give it back as written; one with `;` or `=` in it goes in JSON (`{"a = b": "Pick.output"}`). `derived` and `fitness` read it
with _ for what is not a letter or a digit: `Pick_1`.
**Precision:** `halfWidth` ∝ 1/√n — to halve it run 4× the replications; report a difference only when it exceeds the
half-widths — or, better, compare with `compareTo`: the replications of one seed share their random numbers, so a
`paired` difference whose `diff ± halfWidth` excludes 0 is real even when the two means' intervals overlap.

**Factor paths:** `Owner.key` (an element's catalog key), `network:network.nodeCapacity` / `segmentCapacity` / `trafficPatience`, a list's default order `list:L.orderBy=|pushTime` / `list:L.descending=false|true`, a
node's `network:<node>.capacity`, a track's `network:<From>-<To>.capacity` (`length`, `bidirectional`, `type`, `maxSpeed`), a class of tracks' `network:<class>.speedFactor` / `maxSpeed`, `team:T.members`, `team:T.members[skill=weld]`,
`team:T.requestOrder=Urgent|Oldest`, `downtime:Id.key`, `downtime:Id.enabled=true|false` (a downtime on / off), `reaction:Name.reactionEnabled=true|false`,
`Name.properties.key`, `Src.table`, and a text setting by its texts — a priority expression or a request order written in
place, in JSON when a text holds `|` or `;`: `{"Station.processBy.priority": ["prio", "table('ODF', item.odf, 'prio')"],
"team:T.requestOrder": ["", "|priority desc"]}` (each text one level, checked when the run is built; a request order written in place is `condition|order`, so sorting alone starts with `|`). `simulean_params` lists them under `textFactors` with their current text; names and references (`processBy.team`) are never factors.
A distribution becomes a formula with two factors, its type and the formula: `{"Station.setup.time.strategyType": "Expression",
"Station.setup.time.expression": "max(0, table('T', item.k, 'start') - now())"}` (the type alone is a choice of the numeric distributions).
A distribution's type is varied with the keys of its types: `M2.delayStrategy.strategyType=Triangular|Uniform;M2.delayStrategy.uniformMin=2;M2.delayStrategy.uniformMax=5|6` is three scenarios, Triangular once
(the Uniform's keys are `n/a` there) and Uniform per level. Every number that a type needs and the model does not have must be a factor; validate names those missing. **Metric paths:** `model.kpi:name` (a model KPI: the clock's *Model KPIs* records, `name = expression` over `stat()`, `team()`, `param()` — an element's parameter as the run was built, `param('Line', 'takt.constantValue')`, so a KPI never hard-codes a value a study may vary —, `now()`, `observed()` — the time the statistics cover, without the warm-up: a rate is `stat('Out', 'input') / observed()`, never `now() - 3600` — and the KPIs before it — an OEE is built this way, not by a feature), `model.makespan` (the last entry into any element without outputs, a sink of no-shows or scrap too: for the last patient out, a tally `outAt = now()` on that exit read as `Exit.tally:outAt:max` —
not a stall test), `model.deadlocked` / `model.stalled` (0/1 per run: the mean is the share of runs); per element
`input`, `output`, `content`, `content_avg`, `content_max`, `stay_avg`, `stay_max`, `utilization`, `state:PROCESSING`
(`Exit.input`, `Srv.stay_avg`), a Queue's `stay_p90`, a Sink's time in system `tis_avg` / `tis_p90` (`Exit.tis_avg`); `team:T.utilization`, `team:T.state:HELD`; `list:L.wait_avg`; `reaction:Name.fired`;
`downtime:Id.stops`; a named port's statistic `Owner.Port.statistic` (`Line.Seats.input`: a paced line's station input, `Line.Seats.callOff.output` its call-off orders — the port as the results name it, the same in KPI displays and `stat('Line.Seats', 'input')`); `Element.tally:name:p90`; an element's user property at the end of the run, `Element.property:NAME`
(`Rush Queue.property:late`: a number the build gives it or a reaction sets; validate refuses an unknown one with a
did-you-mean). The topic modules list their own statistics. **`utilization`** of a station is its `PROCESSING` share
only (not `SETUP`, `BLOCKED`, `WAITING_FOR_RESOURCE` or stops; several slots: their mean, while the element's `state:X`
is its busiest slot's — `PROCESSING` while any slot works, so `state:PROCESSING` ≥ `utilization`; a Queue:
`PROCESSING` + `BLOCKED`); of a team, the members' mean busy share (every member state but `IDLE`, `WAITING_DEPARTURE`
and the stop states — `HELD` and `WAITING` count as busy). `simulean_validate` names the closest when one is wrong.
**A team's and a downtime's paths are in `simulean_model`** (each one's `metrics`: the path, the statistic names, a
downtime's `eachTarget` `downtime:Id@<target>` with its targets — a team target's members by name): copy them.

**State names** for `state:<NAME>` (the share of time in it): stations `IDLE`, `PROCESSING`, `BLOCKED` (done, output
refused), `WAITING_FOR_RESOURCE`, `SETUP`, `STARVED` (a Paced Line or a Pick Face: material missing), `RECEIVING` (a
Combiner or Assembly Station holding its main item, waiting for the components; `IDLE` = no main item), `TRAVELING`;
stops `STOPPED`, `BREAKDOWN`, `WAITING_FOR_REPAIR`, `SCHEDULED_DOWN`, `OFF_SHIFT` (a downtime's own `state` when set);
team members (`team:T.state:…`) `IDLE`, `PROCESSING` (working a station's process; `simulean_diagnose` shows a busy
member so), `SETUP`, `HELD` (assigned but kept waiting: for the part, the other members of the job, room downstream, or
until its item leaves), `WAITING`, `TRAVELING_EMPTY`, `TRAVELING_LOADED`, `LOADING`, `UNLOADING`, `TRAFFIC_WAIT`,
`WAITING_DEPARTURE` (a train at the depot, not busy), `STARVED_VEHICLE` (a crane of a storage's work sequence waiting for
a vehicle, not busy) and the stop states. A run with `detail=full` shows each object's
states.

## Optimise, results, present

- `simulean_optimize_start factors=Buf.capacity=1..10 metrics=out=Exit.input fitness=out algorithm=genetic replications=3
  horizon=480`, then `simulean_optimize_status wait=50`. The fitness is maximised; `lo..hi` a range, `a|b|c` values;
  `Site.taskOrder=*` the best order of an Assembly Station's tasks. `algorithm='genetic|annealing'` compares them on the
  same problem (three searches of each; `algorithms` in the answer, the best on average first). `end_p80` in the fitness = what 80 of each 100
  replications of the metric `end` do not pass (a date to promise, not a mean): 10 replications or more.
  The status gives the best candidate; its `page.next` reads the rest (the best's KPIs, the best `candidates`, the
  convergence `history`) with `simulean_results action=read`.
- `simulean_results` lists result sets; `action=read` (the last study as its command answered it, a page at a time:
  `top` / `offset` / `sort`, `detail=full`), `action=export`, `action=chart kind=bar yAxis=out`.
- **What is written to disk:** the `last` set of a run, study or optimisation through these commands lives only in the
  editor's memory (never stored, gone at the next run or domain reload). Only `action=save` (the project's results
  store), `action=export` (files in the results folder), `action=chart` (an image), `simulean_capture` (a PNG) and
  `simulean_record_start` (a take's folder) write, and a run's `file=` / `timeline=` / `compareTo=` CSVs (under
  `Temp/`). `simulean_results action=delete path=<what one of them answered>`
  moves such a file or folder to the OS trash (a run's file or a chart in any folder of the project, when it was new and nobody changed it since), and
  `action=delete resultSet=<id>` removes a set that `action=save` stored; `resultSet=<name>`, the rows that an export with `sqlite` left in the project database (one of the two a call; `note` says how to remove the other) — only what these commands wrote in this editor session (the user's files are refused). Delete what you do not
  need kept; name in your report what you leave. A trial model goes with `simulean_models action=delete model=…`: only one that `new`, `duplicate`,
  `copy_example` or `import` made in this editor session, closed, with nobody else's file or change in it (in doubt it refuses; `eval` counts as somebody else); any other is refused.
- To send a model, or to open the one that somebody sent: `simulean_models action=export model=… file=<path>.simulean` (saved first; `warnings` say what it does not take) and
  `action=import file=…` (a new model with the name of the file, or the first free one; `sentAs` is the name it had). A file that brings code, or would start or reach something by itself (a registered planner, another computer), is refused: the user opens it, if they trust who sent it.
- Camera views, a picture (`simulean_capture`) or a video (`simulean_record_*`): only when the brief asks for them,
  through [topics/present.md](topics/present.md) — checked as text there, not by reading pictures.

## Traps that cost retries

- The time unit (above): seconds unless chosen.
- An unquoted label text (`type = A`) — validate warns *did you mean the text 'A'*.
- A type name: any spelling works (`MultiServer`, `Multi-Server`); a wrong one gets a short did-you-mean.
- A rack's layout (`bays`, `slotsPerBay`, `levels`, `depth`) set by `simulean_set` rebuilds its lanes at once,
  `simulean_apply` when its list ends or before a `lanes[...]` set of that rack; `levels` counts the ground level
  (L0 … L(levels − 1)).
- A milk run's `emptiesOrigins` are the Queues the empty carriers wait in, never the unpacker
  ([warehouse](topics/warehouse.md)).
- A Network team without `homeNode` starts at the network's first node (validate says which, under `info`); a
  Straight team at its own position.
- A priority (`processBy.priority`) changes nothing unless the team's `requestOrder` sorts by it or preemption uses it
  ([resources](topics/resources.md)).
- A Queue has two rule parameter lists: `ruleParameters` (its release rule, `offerRule`) and
  `outputStrategy.ruleParameters` (its routing rule); a list without its rule warns ([logic](topics/logic.md)).

## Patterns that keep a session short

One `simulean_apply` instead of many `simulean_set`; `simulean_repeat` for copies; `factors` / `scenarios` /
`replications` instead of loops; `_status wait=50` instead of sleeping; `simulean_diagnose` instead of a dump script;
`simulean_types` (fields, `listItems`, `help`) and the topic module instead of reading C# or the user guides.
