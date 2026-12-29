# Topic: continuous flow

Read after the core ([workflow.md](../workflow.md)) when material flows rather than moves as items: liquids, pulp, bulk
solids, a process line fed by batches or emptied into containers. Build it in the scene with the `simulean_*` commands
(*In the scene*, below) or as a model file for the runner (`simulean run model.json`,
[`Tools/Runner/README.md`](../../../Tools/Runner/README.md)); both build the same engine model.

## In the scene

| Step | Command |
|---|---|
| place an element | `simulean_add_element type="Tank"` (or `Flow Source`, `Flow Sink`, `Flow Station`, `Flow Split`, `Flow Merge`, `Flow Discharge`, `Flow Batcher`, `Flow Filler`) |
| place one with its 3D model | the presets `Splitting Tee`, `Joining Tee` and the dairy examples `Process Tank` (8 000 L), `Process Silo` (100 000 L, half full), `Pasteuriser` (10 000 L/h, 300 L hold-up), `Rotary Filler` (6 000 L/h) — rates in litres per the clock's time unit |
| join two flow elements | `simulean_connect from="Silo" to="Pasteuriser"`: a **material connection** (a pipe from the outlet to the inlet); a station's first connection is its main output, the second its second output |
| feed or empty items | an ordinary `simulean_connect` between an item element and a hybrid one (`Source` → `Flow Discharge`, `Flow Discharge` → `Sink`, `Queue` → `Flow Filler`, `Flow Filler` / `Flow Batcher` → the next item element) |
| set a key | `simulean_set object="Silo" key="capacity" value=40000` — the keys of the table below |

`simulean_connect` refuses the ends that do not fit, with the reason: items into a tank (use a Flow Discharge), material into
an item element (use a Flow Batcher or Flow Filler), a second input to a tank (join streams with a Flow Merge) or more
outputs than an element has. The connections are exported as each element's `outputs` (material) and ordinary links
(items), so the scene runs exactly as the same model headless.

The module's elements and presets are the Library's *Continuous* pack (`simulean_types pack=Continuous`); the presets'
models and the example come with its content pack (`simulean_packs`: when it is not installed, place the bare elements
or install it). The example `Dairy_Line` (`simulean_models action=copy_example example=Dairy_Line`) is the whole set in one small line:
tankers poured into a silo, pasteuriser, buffer tank with a level band kept by two `LevelReached` reactions, filler of
1 L bottles, a *Bottle Conveyor* to a packing station (a Combiner with one packer) that puts 12 bottles into a tote.

## The elements

Flow elements are joined by their own `outputs` list (names), not by item connections; an item element feeds a hybrid
element through an ordinary connection.

| Type | Keys | What it does |
|---|---|---|
| `FlowSource` | `maxRate`, `quantity` (0 = unlimited), `grade`, `campaign` (`[{"grade": "whole", "quantity": 30000}, …]`) | supplies material at up to its rate; a campaign's lots in turn, over and over |
| `FlowSink` | `maxRate` | takes material at up to its rate |
| `Tank` | `capacity`, `initialLevel`, `maxIn` / `maxOut` (0 = no limit), `unitFactor`, `thresholds`, `holding` (`Mixed` / `Fifo`), `initialGrade`, `gradeTolerance` (0.01) | stores; fills and empties at the exact instant. No `maxOut` feeding another tank directly = an instant transfer: give it its pump's rate |
| `FlowStation` | `maxRate`, `yield`, `holdUp`, `secondFraction`, `bypass`, `consumption` (`[{"name": "steam", "perUnit": 0.2}]`) | processes; `bypass` = the flow passes unprocessed; its hold-up is plug flow for grades |
| `FlowSplit` | `mode` (`Fractions`, `Priority`: the first outlet first), `fractions` | one inlet, several outlets |
| `FlowMerge` | `mode` (`Free`, `Ratios`), `ratios`, `grade` (a recipe's own), `gradeTolerance` | several inlets, one outlet |
| `Discharge` | `quantityLabel` (default `quantity`), `quantity` (default when the label is missing), `mode` (`AtRate` / `AtOnce`), `dischargeRate`, `gradeLabel` (empty = no grade) | **item → flow**: pours each item's quantity into its flow output, then sends the empty item on (an item output) |
| `FlowBatcher` | `batchSize`, `maxRate`, `itemName`, `quantityLabel`, `gradeLabel` (default `grade`) | **flow → item**: collects `batchSize`, then makes an item carrying it in `quantityLabel` |
| `FlowFiller` | `fillRate`, `capacityLabel` (default `capacity`), `fillQuantity`, `quantityLabel`, `gradeLabel` (default `grade`) | **flow → item**: fills each incoming item (a container) up to its capacity, then sends it on |

Every flow element also takes `priority` (an integer, higher first when elements compete for the same material or
room; equal ones share), `capacityGroup` (a name shared by elements that use one limit), `groupCapacity` (the
group's max rate, given by one member; the others 0 or the same value) and `groupUse` (what it uses of the group per
unit of its flow, default 1, > 0: steam per litre).

A Discharge waits for the room it needs when it pours straight into a tank (`AtOnce` needs a Tank); a stopped element
pours, collects or fills nothing until it resumes.

## Recipe: batches poured into a buffer feeding a continuous line

The reference model `continuous_batch_line` (`ContinuousReferenceModels.BatchLine()`): digesters cook batches of chips
(items with `quantity = 40`), the blow discharges each into a blow tank, a washer draws from it to a paper machine and a
baler; the washer speeds up when the tank is high.

```json
{"format": 2, "kind": "model", "model": {
 "Elements": [
  {"Id": "chips", "Type": "Source", "Name": "chips", "Settings": {"mode": "InterArrival", "interArrivalDistribution": {"strategyType": "Constant", "constantValue": 1.6}, "createLabels": ["quantity = 40"]}},
  {"Id": "digesters", "Type": "MultiServer", "Name": "digesters", "Settings": {"capacity": 2, "delayStrategy": {"strategyType": "Constant", "constantValue": 3}}},
  {"Id": "blow", "Type": "Discharge", "Name": "blow", "Settings": {"outputs": ["blow_tank"], "mode": "AtRate", "dischargeRate": 80}},
  {"Id": "empties", "Type": "Sink", "Name": "empties", "Settings": {}},
  {"Id": "blow_tank", "Type": "Tank", "Name": "blow_tank", "Settings": {"outputs": ["washer"], "capacity": 200, "initialLevel": 60,
    "thresholds": [{"name": "high", "rising": 160, "falling": 120}]}},
  {"Id": "washer", "Type": "FlowStation", "Name": "washer", "Settings": {"outputs": ["paper_machine"], "maxRate": 24, "yield": 0.97, "holdUp": 10}},
  {"Id": "paper_machine", "Type": "FlowSink", "Name": "paper_machine", "Settings": {"maxRate": 25}}],
 "Connections": [
  {"SourceId": "chips", "TargetId": "digesters", "ConnectionType": "General"},
  {"SourceId": "digesters", "TargetId": "blow", "ConnectionType": "General"},
  {"SourceId": "blow", "TargetId": "empties", "ConnectionType": "General"}],
 "MaxSimulationTime": 240, "UseFixedSeed": true, "Seed": 1,
 "Reactions": [
  {"Id": "washer_fast", "Sources": ["blow_tank"], "Settings": {"signal": "LevelReached",
    "condition": "signal.threshold == 'high' && signal.rising == 1", "actions": [{"kind": "SetRate", "target": "washer", "value": "30"}]}},
  {"Id": "washer_normal", "Sources": ["blow_tank"], "Settings": {"signal": "LevelReached",
    "condition": "signal.threshold == 'high' && signal.rising == 0", "actions": [{"kind": "SetRate", "target": "washer", "value": "24"}]}}]}}
```

The other way round: a `FlowFiller` between a tank and an item line (containers with a `capacity` label come in
through a connection, leave full with `quantity`), or a `FlowBatcher` cutting the flow into items (bales, lots).

## Recipe: grades, change-overs and off-spec

The reference model `continuous_grades` (`ContinuousReferenceModels.Grades()`): a source's `campaign` alternates whole
and skimmed milk through a pasteuriser (plug-flow hold-up, `consumption` of steam and energy) into a `Mixed` tank
(`initialGrade`, `gradeTolerance` 0.01, `maxOut` its pump), then a `Fifo` buffer to a filler that writes `grade` on each
container; totes labelled `grade = 'cream'` are poured by a Discharge (`gradeLabel: "grade"`) and recombined with
skimmed milk by a `Ratio` merge that makes its own `grade` (`standardised`).

- A mixed tank's outlet is on spec for a grade while the others' share is ≤ `gradeTolerance`. At a constant level V
  and rate q a change-over is off-spec for (V / q)·ln((1 − tol) / tol) — read `mix_tank/offspec_time` — and makes
  V·ln((1 − tol) / tol) of off-spec material (`offspec_quantity`); filling or draining it follows a power of the volume
  ratio. Size the tank or the campaign with these: a campaign shorter than the transition never comes back on spec.
- Plug flow (`Fifo` tanks, a station's hold-up) shifts a change-over by its content / rate and makes no off-spec.
- Items carry the grade as a text label: a batch or a container with more than one grade, or with off-spec material, is
  labelled `off-spec`; a Discharge pours an item labelled `off-spec` as off-spec material.
- A grade only items bring is reported once it flows; name it on a tank (`initialGrade`) to read it as a KPI before the
  run.

## Recipe: recycles, shared capacity and priorities

The reference model `continuous_recycle` (`ContinuousReferenceModels.Recycle()`): a pulp feed (campaign A / B) enters a
`Free` merge before a feed tank; a primary screen sends 25 % to a secondary screen whose accepts (60 %) go **back to the
merge** and whose rejects leave the line; a level band on the feed tank cuts the feed. Beside it two evaporators share
the steam (`capacityGroup: "steam"`, `groupCapacity: 30` on one of them), the first with `priority: 1`.

- A loop is legal when material can leave it (a split's or a station's second output outside it); one with no way out
  is refused at build time, naming its members. An infeasible or unbounded network is an error naming its elements.
- The solver is a linear programme when the network has a loop, a capacity group or differing priorities; otherwise it
  is the original one and the results are unchanged. It maximises what leaves the origins, then serves priorities, then
  shares fairly, and circulates no more material round a loop than needed.
- Grades through a loop: exact with one tank or station holding material on it; with several, each takes the others'
  outlet blend of the start of the interval and the network is re-solved while the blends move (a close
  approximation).
- Throughput first: a priority or a share only chooses among solutions of the same total out of the sources and
  tanks, so a group's capacity goes first to the member that turns it into more output (a lower `groupUse`, no recycle).
- A capacity group then shares its rate in proportion to what each member can take; a free merge in proportion to each
  outside input's offer (a recycle input is not a competitor). An element on a loop counts as its loop, for its priority
  and its offer: what the loop exchanges, never what circulates in it.

## Level and rate signals, and their actions

| Signal | Of | Carries |
|---|---|---|
| `LevelReached` | a Tank with `thresholds` (each `name`, `rising`, `falling` — `falling` below `rising`, the band) | `signal.threshold` (its name), `signal.rising` (1 up through `rising`, 0 down through `falling`), `signal.level` |
| `Full` / `Empty` | a Tank | `signal.level`, `signal.rate` |
| `RateChanged` | any flow element: when it starts or stops moving material, or reaches or leaves its max rate (not at every change) | `signal.rate` (its new rate) |

Signals come only from changes: the initial level raises none, and a level hovering inside the band raises nothing.

| Action | Keys | Effect |
|---|---|---|
| `SetRate` | `target`, `value` (a number ≥ 0 or an expression; a text that is not a number is refused) | sets the max rate of a FlowSource, FlowSink or FlowStation until another `SetRate` |
| `SetFractions` | `target`, `fractions` (one per output, ≥ 0, not all 0) | a FlowSplit in `Fractions` mode splits by these from now on |
| `Bypass` | `target`, `value` (empty or true = on, false = off) | a FlowStation passes the flow straight to its first output |

The build refuses a signal the element does not raise and an action its target does not take, naming both.

## Results

Each flow element answers `flow_in`, `flow_out`, `rate_avg`, `rate_utilisation`; a tank also `level_avg`,
`level_min`, `level_max`, `time_full`, `time_empty` (`<element>/<statistic>`). A hybrid counts its item flow as any
element and its quantity flow with these: a Discharge's `flow_in` is the quantity it poured. With grades every flow
element also answers `offspec_quantity`, `offspec_time`, `grade_changes` and `grade:<name>` (of its throughput: a sink's,
batcher's or filler's inflow, else its outflow); a station with `consumption`, `consumed:<name>` (per unit in).
