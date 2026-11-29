# Recipes

Common modelling needs and how to build them in SimuLean. Calls are the agent commands
([docs/agents/workflow.md](../agents/workflow.md)); in the editor, the same fields are in the inspector. Behaviour
details: [elements.md](elements.md), [mechanics.md](mechanics.md).

## Arrivals and demand

**Keep every order, even when the line is full.** An InterArrival Source that cannot hand an item over stops creating
items (its arrival clock waits). To keep every order, put an unlimited buffer right after it:
Source → Queue (`capacity` = a large number) → line. The backlog is the queue's `content`; the waiting time its `stay_avg`.
A Schedule source keeps its own backlog, but a queue still makes it visible.

**Lost demand (customers who leave when the line is long).** Route at the source by the queue's content: two next
elements — the queue and a "Lost" sink — and `outputStrategy.strategyType = Expression`, `outputStrategy.routingExpression =
content('Queue') >= 10 ? 1 : 0`. Lost demand = `Lost.input`.

**Arrivals from a table** (orders, a production plan, appointments): `simulean_load_table object=Src file=orders.csv`.
Columns `Time`, `Name` (the item type), `Q` (quantity); every other column becomes a label (`due`, `priority`, `job`).

**More or less demand in a study**: vary `Src.demandFactor` (1.2 = 20 % more arrivals or quantities).

## Routing and priorities

Every recipe here stays on the lowest rung that expresses the rule — a field, an expression, a query / order, a reaction —
and a C# choice rule is the last resort ([the escalation ladder](../agents/topics/logic.md#the-escalation-ladder),
[`Choice_Rules.md`](../../Assets/Docs/Choice_Rules.md)).

**By product type or another label**: `outputStrategy.strategyType = Expression`, `outputStrategy.routingExpression = item.type == 'A' ? 0 : 1`
(the index of the next element, in connection order). Or give each receiver an input strategy (`SingleLabel`) and keep
`FirstAvailable`.

**A percentage split**: `outputStrategy.strategyType = Probability`, `outputStrategy.weights = 70|30`. Each item draws once and
waits for its output.

**The least busy of several machines**: `ShortestQueue` (or `RoundRobin`) on the element that feeds them.

**The best destination by a rule** (most open orders, the aisle that holds the family, fast and empty first): one score
per next element instead of nested ternaries — `outputStrategy.strategyType = BestScore`, `outputStrategy.scoreExpression
= get(out.name, 'orders') * 100 - out.content` (or `count(out.name, 'family', item.family)`); the highest wins, ties to the
first in order. `whenBestFull = Wait` makes the item wait for the best when it is full (default `Skip`: the best with room).
To keep an item away from a next element, give that element an admission.

**Serve by priority instead of first come**: give the Queue an offer order — `offerSort = priority desc` (or `due`, or an
expression: `item.prio * 10 + age desc` for urgency that grows while waiting; `count('Kits', 'order', item.order) desc`
for "the order whose kit is complete"). With `offerOrder = AnyAccepted` the items are offered best first until the
receiver takes one. A list with a pull order (`|priority desc`) does it too when several stations share the buffer.

**A machine that accepts only some items while others wait behind**: give the Queue `offerOrder = AnyAccepted`, so a
refused head does not block the rest.

**Open a gate by a reaction** (an admission condition over a property a reaction sets, `element.open == 1` or
`get('Gate', 'open') == 1`): the reaction's *Set Element Property* is enough — writing a property an admission reads offers
the items it refused again at once (the wake-up). A condition that reads something else (`content('Buffer')
< 5`, `now() >= 480`, a table) needs a **Retry** action of the receiver in a reaction on what changes it (the buffer's *Item
Exited*, a clock signal). A Queue released on command and its **Release** action remain the gate that counts items. A max
wait is **not** a gate: it only gives up or reroutes at its limit.

**Repeat a test** (an invalid result sends the item back, maybe several times): count the attempts with a label
(`entryLabels`: `tries = (tries ?? 0) + 1`) and route by it (`item.ok == 0 && item.tries < 3 ? 1 : 0`, output 1 = back).
Send it **back to the input Queue**, which needs room for every item that may return (else the loop deadlocks at the
first return), or through a **zero-time Delay** that sends it back (the station frees its slot first). ⚠ Never connect a
full station to itself: it keeps its slot while it offers the item to itself and the loop deadlocks (it works only while a
slot is spare). `simulean_diagnose` shows such a loop BLOCKED on itself.

## Assembly, kits and batches

**Assemble a product from parts**: a Combiner with `requirements = {2, 4}` needs 3 inputs — the main item (the base)
on input 0, 2 parts of the first kind on input 1, 4 of the second on input 2 (`inputOrder` fixes which upstream element
is which). The parts are consumed; `batchMode = true` keeps them as sub-items.

**A batch of N into one unit**: a Stacker with `capacity = N` releases every N items as one compound item (one
position, `positions = 1`).

**Kitting by key** (each block needs its own parts): the bay is a Combiner with `pullModeType = SingleLabel`,
`singleLabelName = block` and an empty value — each assembly takes the parts whose `block` equals its main item's.
Feed the parts from a Queue with `offerOrder = AnyAccepted`, or from a list. See
[`Assets/Docs/Kitting_By_Key.md`](../../Assets/Docs/Kitting_By_Key.md).

## Warehouse and line supply

The reference model `warehouse_to_line` puts these together headless.

**A warehouse that feeds the line on demand**: put the stock in a Storage System (or Rack) whose *Send To* is a list
(`Stock`); the elements that need it pull from the list with a query (`sku == A`). The storage retrieves the unit — the
units in front are re-homed first — and its transport team (forklifts) carries it to the puller's location.

**Pick faces with kanban**: a Pick Face per SKU (`positions = 2`, `reorderPoint = 1`: one pallet open, one in reserve)
pulling from the stock list; it hands out single pieces and sends the empty pallets out of its `empties` port.

**Trucks of what was consumed**: a Base-Stock Replenisher in front of the storage (SKU table with pieces per pallet and
initial pallets, `truckloadSize`, `leadTime`, optional `unloadingWindows`): every pallet retrieved from the storage is
consumption, and each full truckload of consumption is ordered.

**Totes to the line by tugger train**: pack the pieces into totes — a Combiner per SKU whose main input is a Source of
empty totes (`itemPrefab` = the tote; a short constant inter-arrival keeps one always waiting), the pick face its
component input (`requirements = 4`) and `batchMode` on, so the pieces travel inside the tote — keep the full totes in a
depot queue, and a Milk Run with one tour type (flows depot → stop → line-side unpacker, `maxPerTour`) takes them to the line side
and collects the empty totes from a queue at the stop (`emptiesOrigins`). At the line a Line-Side Unpacker hands the pieces to the
station one by one and sends the empty tote to that queue.

**Goods to person with shelf-lifting robots**: the Warehousing pack's presets — a *Pod Storage Field* (cells of one
pod, each on its own node, placed under the transport network), *Shelf Pods* connected to it (the pods of the start,
their stock on labels `stock_<SKU>`), a *Goods-to-Person Picking Station* (its stock input takes the pods, its main
input the order totes), a *Pod Replenishment Station* for pods running low, *Robot Chargers* under the network and a
*Mobile Robot Fleet* carrying the pods (its chargers in *Energy ▸ Chargers*, its parking nodes). Give the network a
node capacity of 1 so the fleet's deadlock avoidance has nodes to look at, and keep the robot under its pod through
the bay with *Transport By ▸ Release* = *When Item Leaves*. Watch the station's lines per presentation
(`pick_lines` / `source_containers`), the fleet's charging and the forced deadlock resolutions. Let each station call its
pods (`callAhead`, `callOrdersAhead`) and hold several orders on a put wall (`openOrders`): see the Picking Station in
[elements.md](elements.md#picking-station). The example `Assets/Scenes/Showcases/AMR_Warehouse.unity` (reference
model `amr_warehouse`) is built this way: 36 robots, 120 pods, six stations with eight open orders each, chargers and a
one-way grid with deadlock avoidance.

**Sequenced supply (JIS)**: a Call-Off Point on the line's feed emits an order per vehicle; a Sequencing Station fills
carriers in that order; the Paced Line fits the parts at its stations and stops when one is missing. See the reference
models `call_off_buffer_line` and `sequencing_station_lot`.

**A car plant from the Automotive presets** (`simulean_types pack=Automotive`; switch the pack on in the Library tab). The
example `Assets/Scenes/Showcases/Automotive_Plant.unity` and its reference model `automotive_plant`
(`Assets/SimuLean.Net/Testing/ReferenceModels.Automotive.cs`) are built from the same pieces. Each preset is an
existing element with its settings — what is drawn on top is view only — so every key stays a study parameter:

| Preset (`simulean_add_element type=…`) | Places | Keys it sets |
|---|---|---|
| `Body Buffer` | a Queue of bodies on skids | `capacity` 6, `layoutMode = Line`, `separation` 5 m, an Item Carrier mounting the `Skid` |
| `Skid Conveyor` | a Conveyor (Length-Limited Lane) drawn as skid roller beds that follow its length | one lane of 12 m, `speed` 0.25 m/s, bodies 4.9 m long a skid gap (6 m) apart: the length sets how many it holds |
| `Skid Turntable` | a Multi-Server on the skid turntable model, with two view-only reactions that turn its `Table` 90° with the body and back | `capacity` 1, 12 s: a body on the table keeps the conveyor before it waiting |
| `Dip Tank` | a Delay on the dip-tank kit (entry slope, 13 modules, exit slope; each piece's `Roof` hidden), drawn as a conveyor (`itemView = Conveyor`: the bodies dive along the kit's path) | 600 s, `separation` 6 m, `capacity` 15 (what its kit holds a skid gap apart) |
| `Colour Bank` | a Resequencing Bank of skid lanes drawn as conveyors (`laneView = Conveyor`: bodies roll to their places and come in square to the lanes) | 4 × 4, `laneRule = SameGroupTail` and `releaseRule = GroupRuns` on `colour` (runs of up to `maxRun` 10), `maxWait` 600 s |
| `Body Paint Booth` | a Multi-Server on the paint tunnel (`hiddenParts` Roof, Glazing) and a Reaction | triangular 38-42-48 s, `setup` on a `colour` change (20 s); the reaction sets each body's look to `item.colour` on `ItemEntered`, Immediate |
| `Curing Oven` | a Delay on a U-turn oven kit (2 rows of 11 modules, roofs hidden) drawn as a conveyor: two `Oven_Turn` turning chambers at the far end turn each body across to the exit row on their tables, rails between them | 900 s, `separation` 5.4 m |
| `Paint Inspection` | a Multi-Server on the paint tunnel (roof and glazing hidden) | 30 s, `entryLabels` `defect = pick(95, 0, 5, 1)` |
| `Selectivity Bank` | a Resequencing Bank drawn as a high-bay body store (a bay of 8 compartments per lane, its `EntrySocket` / `ExitSocket` at the infeed / outfeed) with its stacker crane as a resource: a *Body Store Crane* team of one under it, the points `Store Infeed` / `Store Outfeed` | 6 × 8, `SameGroupTail` on `colour`, `sequenceLabel = seq`, `maxWait` 900 s; `transportBy` the crane (3 m/s, 6 s per take or set-down), which takes each body from its compartment to the outfeed; the put-away is the transport of an infeed lane of capacity 1 (`location` `Store Infeed`, `transportBy` the crane) |
| `Body Store Crane` | a resource team of one body store crane | Straight, `speed` 3 m/s, `members[0].loadTime` / `unloadTime` 6 s |
| `Line Buffer` | a Queue in front of the line | `capacity` 3, `Line`, `separation` 5.5 m |
| `Final Assembly Line` | a Paced Line | 20 positions × 6 m, takt 60 s; Trim 2, Wiring 5, Glazing 10, Wheels 16 (work 40-47-58 s, one kit each), Marriage 8 and Seats 12 (`matchLabel = vehicle`, called off at the line; the seat set shown at the body's `SeatSocket`); skillets with a hanger section 6–9; fitted parts shown as the empty `Fitted Parts Hidden` child |
| `Part Sequencer` | a Resequencing Bank | 4 × 3, `SequenceFit` on `vehicle`, `maxWait = 0` (the seats' supplier in the example: 5 lanes) |

Steps, as the reference model builds them: orders as a Source (every 58 s, `seq = id + 1`, `colour = pick(…)`,
`repaint = 0`) → `Body Buffer` → eight welding Multi-Servers (42-46-52 s) with a 12 m `Skid Conveyor` between each two →
skid conveyor, `Skid Turntable`, skid conveyor → a BIW buffer Queue (12) → turntable → `Dip Tank` → its exit skid
conveyor → a turntable where the repaints join → `Colour Bank` → `Body Paint Booth` (a colour change is a setup by a
matrix table `from` / `to` / `time`) → conveyor, turntable, conveyor, turntable → `Curing Oven` → `Paint Inspection` →
a turntable routing `item.defect == 1 ? 1 : 0`. Output 1: a skid conveyor holding one body before sanding, then
conveyors and turntables back along the hall to the repaint turntable (`entryLabels` `repaint = 1`). Output 0: two
turntables and a conveyor to the store's infeed lane → `Selectivity Bank` → its outfeed skid conveyor → the line buffer
(in the example a skid conveyor holding three) → `Final Assembly Line` → a lane of five cars to the yard Queue → a Sink.
Give each straight run of the layout a skid conveyor (its length and speed: how many bodies it holds and how long they
take) and each corner a turntable. Give the booth's colours to the body model through the *Item Materials* tool. On the
line, the Marriage and Seats call-off destinations are the powertrain line and the seat supplier, each feeding the
station through a `Part Sequencer`; each working station's `operators` is its own team of one operator.

Kit supply to the line, with teams: trucks as a Source (24 bins every 24 min, `part = id % 4`) → a receiving dock Queue
(24, `transportBy.team` = a forklift team) → an inbound `Pallet Rack` (Storage, carried by the same forklifts) that
publishes its stock to a list → a supermarket put-away Multi-Server (2 at once, 30 s, `processBy.team` = two pickers)
pulling from that list → the supermarket, a carton flow rack (a Storage of 10 lanes of 4, FIFO, `releaseAfterDwell`
on: each bin passes on once put away; `putAwayByTransport`, carried by the pickers) → the `Tugger Train` (Warehousing:
team of two tuggers, `capacity` 8, `trains` 2, `departure = Schedule` every 360 s, load and unload 15 s, one stop and
one flow per station, `filter` `part == k`) → a `Line-Side Rack` (Manufacturing: each bin split into 4 kits) per
working station, listed as that station's `feeders`.

## Time

**A transit, a cure, a wait without capacity**: a Delay (every item its own time, all at once). **A tank or an oven of so many places**: the same Delay with *Capacity* set (finished items keep their place until they leave).

**A conveyor with travel time**: a Conveyor (accumulation limited by length) followed by a Delay with the travel time —
the Conveyor alone has no transit time.

**Times that depend on the item**: an expression in the distribution, e.g. a constant of `2 + 0.1 * item.size`.

**Failures**: a Downtime of kind MTBF/MTTR on the machines (Immediate: the process pauses and resumes). **Shifts**: kind
Shift with the week's pattern and the holidays (AfterCurrent: the job in hand finishes). **Planned maintenance**: kind
Periodic or Timetable.

## People and vehicles

**Operators at the machines**: a team (`simulean_add_team name=Operators members=3`), and `processBy` on the
stations. Release them when the item leaves (`ItemLeaves`) if they must unload a blocked machine.

**Operators with skills**: labels on the members (`skill = 'weld'`, a `name = expression` record: text in quotes) and a requirement with a query
(`count#query#label`: `1#skill == weld#welder` — a query is `field op value`, without quotes).

**At most N items in a zone at once** (a rework zone, a test bed, a crane's N moves): a **token pool** — a team of N
members with `travel=Abstract` (the Library's *Teams ▸ Token Pool* preset, or `simulean_add_element type="Token Pool"`, then
its members; or `simulean_add_team name=ZoneTokens members=3 travel=Abstract`), requested by each
station of the zone (a requirement of that team, `processBy.acquire = InOrder` when it is taken before the station's own
operators) and released when the item leaves the zone. The waits, the utilisation and `maxWait` work as for any team, and
`simulean_diagnose` shows who holds the tokens. ⚠ Not a counter property raised and lowered by reactions: that gate is
checked at one instant and can be exceeded (two items admitted at the same time).

**AGVs, forklifts, cranes**: a team of carriers and `transportBy` on the sending element; a transport network
(nodes + tracks) or a travel matrix gives the travel times; elements need a `location` node.

## Running and measuring

**A warm-up and replications**: `warmup = 480`, `replications = 10` — read `{mean ± halfWidth}`, not one run.

**Stop when an order is complete**: `StopAt = Exit`, `StopAtCount = 500` on the clock; the makespan is
`model.makespan`.

**Time in system per product**: on the sink, `tallies = tis = age`, `tallySplit = type`; metric
`Exit.tally:tis[*]:mean` (over every product the Sink gives it built in: `Exit.tis_avg`).

**A KPI in working days**: `derived = days=span/16` (16 working hours a day), with `span=model.makespan`.

**Why does my model stop moving?** `simulean_diagnose`: what each element holds and waits for, the requests nobody
serves, the resources and what they do.

**Compare designs**: one call with `factors=Buf.capacity=2|4|8;team:Operators.members=2|3`, a `where` to drop combinations,
or hand-picked `scenarios`. **Find the best**: `simulean_optimize_start` with the parameter ranges and a fitness.
