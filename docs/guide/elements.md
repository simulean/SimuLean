# Element behaviour reference

What each element does, exactly — the points where discrete-event tools differ and a model built from another tool's
habits goes wrong. **Key** = the catalog key a study varies (`Owner.key`); the scene field has the same name unless
stated. Shared mechanics (links, routing, labels, stops, resources) are in [mechanics.md](mechanics.md); what each
statistic means in [results-and-data.md](results-and-data.md). ⚠ marks behaviour that often surprises.

The names are those of the Library. An entry that you do not find here by its name is probably a preset: one of these elements with a look and
usual values ([which one](#presets-which-element-each-one-is)).

**General**

| Element | In one line |
|---|---|
| [Source](#source) | Creates items: by inter-arrival time, by a rate that changes during the day, or from a table of arrivals |
| [Sink](#sink) | Takes items out of the model (optionally keeps them) |
| [Queue](#queue) | A buffer of N items, oldest first |
| [Conveyor](#length-limited-lane-and-conveyor) | A lane with a length and a speed |
| [Accumulation Lane](#length-limited-lane-and-conveyor) | A lane whose capacity is its length, with no travel time |
| [Transfer](#transfer) | A conveyor junction: several inputs and outputs, one item at a time |
| [Multi-Server](#multi-server) | N parallel processing slots, no queue in front |
| [Delay](#delay) | Every item waits its own time, all at once; no limit unless `capacity` is set |
| [Combiner](#combiner) | A main item + N components → one assembled item |
| [Separator](#separator) | A container → its contents, or an item → N copies |
| [Assembly Station](#assembly-station) | A job through a network of tasks that draw materials by SKU |
| [Picking Station](#picking-station) | An order container filled from stock by a pick list |
| [Stacker](#stacker) | Builds stacks at N positions, released as one compound item |
| [Storage System / Storage Rack](#storage-system-and-storage-rack) | Lanes of stored units (pallet rack, drive-in, push-back, floor…) |

**By pack**

| Element | Pack | In one line |
|---|---|---|
| [Paced Line](#paced-line-manufacturing) | Manufacturing | An indexing assembly line, with its takt and its stations |
| [Resequencing Bank](#resequencing-bank-manufacturing) | Manufacturing | Parallel lanes that restore a planned sequence or form colour blocks |
| [Sequencing Station](#sequencing-station-manufacturing) | Manufacturing | Fills carriers with one piece per call-off order, in sequence |
| [Line-Side Unpacker](#line-side-unpacker-intralogistics) | Intralogistics | Empties carriers at the line, piece by piece |
| [Call-Off Point](#call-off-point-intralogistics) | Intralogistics | Orders the parts of each vehicle that passes |
| [Pick Face](#pick-face-intralogistics) | Intralogistics | The picking location of one SKU, with its replenishment |
| [Base-Stock Replenisher](#base-stock-replenisher-intralogistics) | Intralogistics | Truckloads that replace what has been consumed |
| [Milk Run](#milk-run-intralogistics) | Intralogistics | A vehicle with several carriers on fixed tours |
| [Cross-Belt Sorter](#cross-belt-sorter-intralogistics) | Intralogistics | A loop of carriers that takes each item to its chute |
| [Agenda](#agenda-healthcare) | Healthcare | Books every arrival into a slot and releases it then |
| [Erection Dock](#erection-dock-shipbuilding) | Shipbuilding | Erects blocks in order on a hull that stays |
| [Flow Source, Tank, Flow Station…](#flow-elements-continuous) | Continuous | Nine elements for material that flows: liquids, bulk |

**What is not in the flow** — the teams of people and vehicles, the networks they move on, lists, downtimes, reactions, data tables, experiments: [Tools](#tools).

## Source

Three modes (`mode`): **InterArrival**, **RateTable** and **Schedule** (the scene default).

**InterArrival** — `itemsPerArrival` items per arrival (default 1: a batch, such as a truck of 4 pallets, comes at
once and its items leave one after another); gaps from `interArrival*` (the scene default is Exponential, mean 5),
divided by `demandFactor`.
- The first arrival is at the **first sampled gap, not at 0**.
- ⚠ **When the next element refuses**, the source keeps that one item, shows BLOCKED and **stops its arrival clock**.
  Arrivals that would have happened meanwhile are not created (no backlog); the next gap is counted from the moment
  the item leaves. This models a blocked supply, not lost demand: to keep every order, put an unlimited
  [Queue](#queue) (or a list) right after the source and read its content.
- There is no maximum number of items: it creates until the run ends.

**RateTable** — arrivals at random whose rate changes by period: the peaks of a shop, the hours of an emergency department. The periods are `ratePeriods` (`start`, and `rate` in arrivals
per model time unit) or a table with the columns `Start` and `Rate`; `demandFactor` multiplies the rates.
- The rate is 0 before the first period. ⚠ The last one holds until the end of the run: finish with a period of rate 0 to close the door.
- One item per arrival. When the next element refuses, it behaves as InterArrival: it keeps that item and draws the next arrival once it has left.

**Schedule** — one event per table row: columns `Time` (absolute), `Name` (the item type), `Q` (quantity, default 1);
**every other column becomes a label** of the items. The table comes from a data table, a file or an SQL query
(`simulean_load_table`, `tableSource`).
- Rows are processed in table order (not sorted); a row whose time has passed fires at once. `Q` must be a whole
  number (`2.0` counts as 1). `demandFactor` scales `Q`, carrying the fraction from row to row.
- ⚠ **When refused, items go into an unlimited backlog** and the schedule keeps running; the backlog is sent oldest
  first when the next element frees up, and at each arrival before the new items, which queue behind it (no item
  overtakes a held one). Pushing to a list, every item is advertised and the pullers choose.
- **Items that come on lorries** (*Carrier Column*, `carrierColumn`: a label column, e.g. `lorry`): those of consecutive rows with the same time and
  value come inside one item, called as the column; a Separator takes them out and lets the empty lorry go. *Carrier Prefab* is its look, *Carrier
  Floor* the deck where the load is packed.

**All modes** — `createLabels` sets labels on every item as it is created, `name = expression` records like every
label (`prio = 5`, `sku = 'A-07'` — text in quotes, `mix = pick(0.7, 'std', 0.3, 'rush')`, `due = now() + 480`,
`serial = id`); a Schedule table's column of the same name overrides them. **Item size**: with `sizeFromModel` (default on) the items get the size
of the `itemPrefab` (labels `width`, `height`, `length`, metres) where their labels or table columns set none — a
label always wins; headless the size travels as `modelWidth` / `modelHeight` / `modelLength`. **A stopped source** (a downtime on it,
`arrivalsOnStop`): **Hold** (the default) — it cannot hand items over, so InterArrival and RateTable keep the item that came
and stop their clock, and Schedule keeps its timetable and fills its backlog (the rows leave together when the stop ends);
**Pause** — no arrivals during the stop, the time to the next one (and a Schedule's whole remaining timetable) is shifted
by the stop, except the periods of a RateTable, which stay at their hours: nothing piles up (a supplier that does not work); **Lose** — the arrivals come and are dropped, counted in
`lost_arrivals` (customers who find the door closed). A source holds no content and has no stay time.

## Sink

Takes every item (never full). `keepItems` keeps them (a finished-goods area): they stay at rest, the run monitor does
not count them as waiting, and the makespan includes them.
- ⚠ Its `content` is the **cumulative count received** (it never decreases) and its "utilisation" is the share of time
  since the first item arrived. Read `input` (or the metric `Sink.input`) for throughput.
- No stay times are recorded at a sink; it records the **time in the system** of each item instead (`tis_avg`, `tis_p90`…).

## Queue

A buffer of `capacity` items (default 100), held oldest first. **The receiver chooses** what it takes — combine the
receiver's input strategy with the queue's release mode — and the queue chooses what it offers first (`offerSort`).
- An arriving item passes straight through when nothing is waiting and the next element accepts it (stay 0).
- **Offer order** (`offerOrder`): `FIFO` (default) offers only the oldest item, and ⚠ a refused head holds back
  everything behind it (head-of-line blocking); `AnyAccepted` offers held items oldest first (up to `offerScan`, 0 =
  all) until one is accepted — use it in front of elements that admit only some items (by label, kitting by key).
- **Offer by** (`offerSort`, empty = oldest first): order keys `key [desc], key …` — a label, a built-in (`priority`,
  `age`, `created`…) or an expression over the item and the queue (`item.prio * 10 + age desc`,
  `count('Kits', 'order', item.order) desc`): the best is offered first, ties oldest first. With `FIFO` only the best is
  offered (a new best arrival is offered at once); with `AnyAccepted` they are offered best first. Keys are read live.
- New arrivals are accepted up to capacity while the head is blocked.
- **Items that do not wait for ever** (*Max Wait*, `maxWait`: a time or an expression; empty = no limit). When it is over, *On Timeout* (`onTimeout`) says what happens: *Keep Waiting* (the default:
  it is only counted), or *Reroute* / *Give Up*, which send the item to *Timeout Target*, for example a Sink for the customers who leave
  ([the rules](../../Assets/Docs/Resource_Primitives.md#4-a-limit-on-any-wait-max-wait)).
- **Fewer setups** (*Group By Setup*, `groupBySetup`, off): it offers first the items that the next station is already set up for; *Group Limit* (`groupLimit`, 0 = none) is the most that may go ahead
  of the oldest. An order that no formula gives can be a rule of your own (`offerRule`, [Choice_Rules.md](../../Assets/Docs/Choice_Rules.md)).
- Its state: IDLE when empty; **BLOCKED** while it holds items none of which can leave now (no destination could take
  the head — any of the first items with `AnyAccepted`); PROCESSING otherwise. Items waiting in a list for a puller are
  not blocked. Its "utilisation" is the share of time **not empty** (PROCESSING + BLOCKED), as 100 % − empty in a
  queue's state chart.
- No timed work: a stop only refuses items in (and, if Immediate, out). Under an **off-shift** (AfterCurrent) stop it
  keeps releasing items.
- With a carrier team on its output (`transportBy`), every held item gets its own carrier request, in order.
- **Release on command** (`gated`; it was the Gate Queue element): items leave only when **released** — a
  release of n lets the next n items go, oldest first; unused releases are kept, so releasing 5 on an empty queue lets
  the next 5 arrivals through. A reaction's **Release** action releases it (how many: its value, empty = 1): orders
  every period, a kanban that releases one per item leaving the station; also the Release button of the inspector in
  Play. Items waiting for a release are not BLOCKED. (A gate a reaction opens by a property needs no queue: the write
  offers the refused items again — [recipes.md](recipes.md#routing-and-priorities): *Open a gate by a reaction*.)
- **Riding on a crane** (`ridesOn`, `rideNodes`; also on a Length-Limited Lane): a buffer carried by a team member — a
  quay crane's platform. Carriers drop and take its items at the node of *Ride Nodes* nearest to that member (one per
  bay along the crane's rail), and a vehicle on its way when the crane moved drives on to the new place. The items stay
  in the buffer, counted as usual. *Ride sockets* (`rideSockets`, view only) draw its items on those sockets of the
  member's model instead of at the queue — item 1 on the first, the rest stacked on the last — and they follow the
  member: a quay crane's two platforms on `BackreachSlot_1..3` and `BackreachSlot_4..6`. *Hand-over* (`rideHandOver`,
  view only, default *Off*) draws a carrier's load or unload there as a lift: *Set Down* — the load rises from the
  carrier's deck to its socket over the unload time (the crane's portal trolley lifting the box off the AGV, which is
  seen to wait under the crane until the box is up); *Pick Up* — it comes down from its socket to the deck over the
  load time; *Both*. Give *Set Down* to one buffer only of those riding one member. The lifted load passes over the
  loads already on the other sockets. *Lifter part* (`rideLifter`, view only, empty = the load moves alone) names the part
  of the member's model that lifts it — the library quay crane's `PortalTrolley`: it travels over the carrier's deck,
  lowers its spreader on its ropes, carries the load to its socket and is hoisted clear (the reverse for *Pick Up*). A
  crane that sets a load down on a buffer riding on it lowers it onto the buffer's free socket.

## Length-Limited Lane and Conveyor

One or more parallel lanes (`laneLengths`) whose capacity is a **length**: an item takes its `length` label (else
`defaultItemLength`, 1) plus `gap` (0.2) to the item before it. `maxItems` (≤ 0 = unlimited) limits the count too.
⚠ Items from a Source with `sizeFromModel` (default on) carry their model's `length` (e.g. 0.3 m), so
`defaultItemLength` applies only to items without one: for a fixed length per item set `sizeFromModel = false` on the
Source, or a `length` label.
In the Library it is placed through two presets: **Conveyor** — one lane with a speed and a roller-conveyor look that
follows the lane's length — and **Accumulation Lane** — one lane without speed (trucks at a gate, blocks on a quay,
pallets of several lengths), its outline painted on the floor.
- An item goes to the first lane (lowest index) where it fits; no balancing between lanes. An item longer than every
  lane is accepted only by an empty lane, and only with `acceptOversizeOnEmptyLane` (default on) — otherwise it is never accepted.
- Items leave in global arrival order (FIFO across lanes); a refused head blocks the whole element.
- **`speed`** (length per time unit; default 0): with 0 an item is at the exit as soon as it enters (an accumulation
  buffer); with a speed it is a **conveyor** — each item takes its lane's length ÷ speed to reach the end, then leaves
  from the front of its lane (items accumulate behind a refused front; lanes leave in order of arrival at their end; no
  item passes straight through). A stop pauses the conveying. The Conveyor preset comes with 6 m at 0.3 m/s, the Accumulation Lane with 8 m and no speed.
  ⚠ An item enters only when the one before has moved clear of the entry, so a conveyor takes at most speed ÷ (item length + `gap`) items per time unit.
  *Move Up At Speed* (`moveUpAtSpeed`, off): the items that wait at the front roll up at the speed when one leaves; off, they are in their new place at once.
- **Carriers** (`entryPitch`, `entryPhase`; with a speed): the lane is a chain of carriers passing its entry every
  `entryPitch ÷ speed`, one of them at the time `entryPhase` — a sorter's trays, a chain conveyor's carriers. An item
  enters only as a free carrier passes, one item per carrier, and waits upstream in between; the lane holds one item
  per carrier on it (⌈length ÷ pitch⌉), whatever their lengths. A lane further along the same chain takes the first
  one's phase plus the travel between their entries, so items keep their carriers from one lane to the next.
- **Slot lanes** (`slotLane`, no speed only): each lane is a row of fixed slots where pallets or roll cages stay where
  they are set until they leave. `slotAccess = Tail` (default): a load goes right behind the rearmost one and the head
  leaves first, as trucks driving in from the tail; `Side`: every slot is reached from a walkway, a load takes the free
  slot nearest the head and the oldest leaves first. `slotNodes` (a transport node per slot): a carrier sets each load
  down and collects it at its own slot, one carrier per lane at a time.
- **A shaped conveyor** (the lane's own bed, *Rollers*, with *Segments*): straights, arcs and inclines in flow order,
  so one lane turns corners, curves and climbs; its length is the bed's centre line and its items ride along it. The
  agent commands lay shaped lanes and Transfers and check every joint (`simulean_add_element route=`,
  `simulean_connect`, `simulean_model section=conveyors`).
- **Photo-eyes** (`sensors`: name, distance from the entry, lane, jam time; in a scene, *Lane Sensor* children of the
  lane): each is blocked while an item covers it and raises `EyeBlocked`, `EyeCleared` and `EyeJammed` (a reaction can
  keep one sensor's signals, `sensor`); `eye('Lane', 'PE1')` reads one in an expression (1 blocked, 0 clear).
- **Admit While Leaving** (`admitWhileLeaving`, off by default; with a speed): the item at the front, the next to leave,
  counts as gone for an item on its way, so a one-tote zone between two Transfers takes the next tote while the one
  on it runs off. The lane never holds more than its room.

## Transfer

A conveyor junction as one module: a pop-up transfer, a corner or an angled merge with several inputs and outputs,
**one item at a time**. Its time depends on the pair it serves: the input leg and the output leg at `speed`, plus
`liftTime` when the heading changes by `liftAngle` (default 60°) or more — with the defaults 0.8 s straight through and
1.5 s sideways. The output is chosen when the item enters (`outputStrategy`) and kept: the item waits in the module
until that output has room. In a scene the module's ports (lane, heading) give the legs and headings and its body is
generated from them; `simulean_connect` adds corner and side Transfers where lanes meet. Inputs and outputs must be
plain flow connections (no carried, walking or list links).

## Multi-Server

`capacity` parallel slots ("servers"), each processing one item for a time drawn from `delayStrategy` (keys = the field paths:
`delayStrategy.strategyType`, `delayStrategy.constantValue`, `delayStrategy.uniformMin`…).
- ⚠ **No queue in front**: a full station refuses items, which wait upstream. Put a Queue before it.
- The time is drawn **when processing starts** (after its resources arrive), with an expression it can read the item.
  Each slot draws from its own random stream. Free slots are used in rotation.
- **Setups** (`setup`, keys `setup.when` / `setup.label` / `setup.setupFirst` / `setup.time` / `setup.setupBy.team`… / `setup.keepForProcess`): before
  each item (Each Item) or when the item's label changes **at that slot** (Label Change; the slot's first item too by
  default); any time distribution; by the machine alone, a team of its own, or the process's operators kept for the
  process (see Mechanics ▸ Resources). The slot is SETUP meanwhile. A table can give the time from each product to each other (`setup.matrix`), and `setup.after` does it once the item has left, as a
  cleaning ([Setups_And_Changeovers.md](../../Assets/Docs/Setups_And_Changeovers.md)). The Combiner, the Picking Station, the Assembly Station, the Stacker and the Erection Dock have setups too.
- A finished item that cannot leave stays in its slot (BLOCKED), so the free capacity shrinks. Finished items leave in
  the order they finished (`offerOrder` `AnyAccepted` lets any of them go first to a receiver that accepts it).
  ⚠ Connected to itself (a repeat loop) a full station deadlocks: the item keeps its slot while offered back — send it to
  the input Queue or through a zero-time Delay ([recipes.md](recipes.md#routing-and-priorities): *Repeat a test*).
- **Stops**: Immediate pauses every slot and resumes with the remaining time (nothing lost or restarted);
  AfterCurrent lets the items in process finish and refuses new ones.
- **Resources** (`processBy`): the item enters the slot first, the slot requests the team (WAITING_FOR_RESOURCE) and
  processing starts when all of them have arrived; they are released at the end of the process (default), when the
  item leaves (`ItemLeaves`, kept while blocked) or when it enters another element (`AtElement`); `HoldFor` lets them
  go after their own time. *Before The Part* (`processBy.acquireBeforeEntry`, off; only this element has it): the team comes first and the part waits upstream.
- **Reserve the exit** (`reserveExit`, off): a job starts only once a place is promised at the next element, so a finished item never waits in its slot
  ([how](../../Assets/Docs/Resource_Primitives.md#2-reserve-room-downstream-before-a-job)). The Combiner, the Picking Station, the Delay and the Storage have it too.
- `utilization` is the mean over the slots (one busy slot of three = 1/3); the element's state shows PROCESSING while
  any slot processes.

## Delay

Every item that enters waits its own time (`delay*`, drawn on entry), all at once, with no queue — a treatment at home,
drying, transit. No limit by default; `capacity` (0 = no limit) bounds the items it holds, in their delay or finished and
waiting to leave — a tank with so many hangers, an oven of so many places; a freed place takes the next item. Not able
to use resources.
- An Immediate stop pauses every item's delay; an AfterCurrent stop lets them run.
- Finished items that cannot leave wait in finishing order.
- **Reserve the exit** (`reserveExit`, off by default): an item's delay starts only once a place is reserved for it
  where its routing sends it — a swap onto a station place starts when the place is free, not before.
- **Drawn as a conveyor** (*Item View* = Conveyor, `itemView`; view only, results unchanged): the items travel one
  behind the other along a path through its own model (its kit pieces' `Path_n` points, then `conveyor.waypoints`),
  turning on its turntables. *Reverse* (`conveyor.reverse`, default off) runs that path from its end to its start with
  the items facing the way it was drawn, so they are seen backing in — a truck reversing into its lane. *Back from*
  (`conveyor.backFrom`, default 0 = none) is a reversing point: the path point, counted from the entry (with only
  waypoints, waypoint n is point n + 1), where the items stop and back along the rest of the path facing the way they
  came — a truck driving past its lane, then backing in. Draw the path the way it drives: forward to the reversing
  point, then the backing leg; when that leg starts back along the way in, the truck does not turn at the point.

## Combiner

A **main item** (the job) plus the required number of **components** from each component input → assembled for a
drawn time → the main item leaves (`capacity` = assemblies in parallel).
- ⚠ **Inputs**: with K values in `requirements` the Combiner needs **K + 1 inputs** — input 0 is the main input,
  input k the component input k−1. `requirements = {2}` means one main input and one component input that brings 2
  parts. Which upstream element feeds which input: the order in `inputOrder`, else (in a scene) the Hierarchy order of
  the upstream elements. A list can feed any input (`listInputs`).
- ⚠ **Components are accepted only while an assembly is gathering** (it has its main item): they cannot be staged
  before the main item, they wait upstream. Each goes to the first gathering assembly whose matching admits it.
- **Matching** (`pullModeType`): `Default` (any), `SingleLabel` (a label equal to a value; with an empty value,
  the main item's own value — kitting by key), `MultiLabel` (any of several pairs). A number matches a numeric label,
  a text a text label (`sku = 'Garments'`).
- `updateRequirements` reads each requirement from a label of the main item; a main item without the label needs the
  configured number. The default `requirements` is `{2}` (scene and config).
- **Output**: the same main item (same id and labels). Components are consumed (`batchMode` off) or travel on as
  sub-items (*Keep components*, `batchMode`, on): a Separator downstream finds something to unpack only with it on. Their labels are not merged unless *Copy Component Labels* (`copyComponentLabels`, off) is on: then
  the main item takes those it lacks, from the first component that has each.
- **Load height** (`heightLabel`, default `height`; empty = off): the main item leaves with its own height plus the
  layers of components on it, each layer as high as its highest part — `partsPerLayer` parts a layer in arrival order,
  or (0) laid out on the main item's `length` × `width` as the view packs them. Set only when every component has a
  `height` (and, by footprint, the main item and the parts a `length` and a `width`) — e.g. a palletizer's pallet, so
  a storage with physical dimensions can check it. A walled container (a tote, a roll cage: label `loadFloor`, set from
  its model) takes the parts **inside**: it keeps its own height unless its contents stand out of it.
- **Decanting into stock** (`stockFromComponents`, off by default): when an assembly's process ends, each component's
  units are added to the main item's numeric label `stock_<SKU>` — a case decanted into a tote fills the tote's stock,
  which a Picking Station with `sourceContainers` picks from. The SKU is the component's label `stockSkuLabel` (default
  `sku`; absent = its type), the units its label `stockUnitsLabel` (default `units`; absent = 1, 0 or less adds nothing),
  the prefix `stockLabelPrefix` (default `stock_`, the Picking Station's; an empty name keeps the default); a stock the
  main item already holds is added to. It works with or without `batchMode` (with it the components also travel on as
  sub-items: do not count them twice).
- ⚠ The Combiner's input/output count main items only; components are not counted at the Combiner.
- Stops pause the assembly time; a stop that refuses items also closes the component inputs (components wait
  upstream until the resume).
- **View**: `componentEntries` — where each component input's parts wait (a Transform per input, they pile up on it);
  with `visualMode` *Attach* the components are packed on the main item (a pallet or tote: on its load) and, with
  `animateAssembly` (default), travel onto it one after another during the process. `componentLayout` *OnLoad*: each
  component goes straight to its place in that load as it arrives, so the load grows at the station (a palletizer, a
  tote packer; the library's Palletizer and Tote Packer use it); before the main item arrives they wait behind it.
  The AMR warehouse showcase (`Assets/SimuLean.Packs/Showcases/Scenes/AMR_Warehouse.unity`) packs its orders with one.
  `drawMainItem` (*Attach*, default on): off, the main item only carries its components (a batch header with a tote
  on it): its own look is hidden while it carries them and they ride on its base, where it stands, instead of on its
  top. View only (labels, sizes and results unchanged); it stays hidden after a Separator takes them off.

## Assembly Station

One job at a time through a **network of tasks** (`tasks`: each with its id, the tasks it follows, its materials, its duration and its priority) run
by up to `workerCount` at once. A task starts when its predecessors are done **and** its materials are in stock;
materials come by SKU (the item's type) from a shared stock (`stockCapacity`, −1 = unlimited) fed by `StockInput`
connections. The job leaves with all materials as sub-items.
- Stock is kept between jobs and admitted even with no job present. ⚠ A stock smaller than one task's needs deadlocks.
- With resources, one request per task: they stay for the whole task. Shared equipment that only comes now and then (a crane, a hoist) goes in the
  task's *Loads*: the team, how many loads and the time of each. It is free for other tasks between two, and the work waits for the load it needs.
- The tasks can come from a data table (*Tasks Table*): `task`, `duration`, `after`, `resources` (`masons:2`), `loads` (`crane:40:0.1`), `materials`,
  `at`, `priority`, `not_before`, `end_not_before`.
- Where several tasks wait for the same people, the first that asked goes first. *Task Rule* changes that (the longest way to the end first, the
  shortest task…), and *Task Order* names them one by one: `slab > walls > stairs`. The *Optimizer* looks for the best order: a parameter `taskOrder` with
  no texts to try, beside the members of the teams. The rule and the order do not go over a task's *Priority*.
- Times that are not sure: *Task Time Factor* is drawn for each task, *Works Time Factor* once for all the tasks of a job. With the first alone, long and short
  tasks cancel each other out and the range of the end comes out too narrow.

## Picking Station

An order container arrives on the main input; when **every** line of its pick list is in stock, the items are picked
into it (no partial picks) for the drawn time, and it leaves with them as sub-items. The pick list: a table
(`pickTable`, matched to the container by `keyColumn` / `containerKeyLabel`), labels `pick_<SKU>` on the container, or
a static list — the first non-empty one. The SKU is the item's type.
- ⚠ An empty pick list: the container passes unpicked, still taking the process time.
- ⚠ When each container leaves, the remaining stock goes to the returns output, or is **discarded** if there is none —
  stock does not persist between orders (unless *Return Leftovers* is off).
- **Source containers** (*Source Containers*, off by default — goods-to-person): what reaches the stock input is a
  container holding several SKUs (a shelf pod), its stock on its labels `stock_<SKU>`. Each line takes its pieces from a
  container present that holds the SKU — partial picks across containers are fine — after turning it when the line asks
  for a face (`face_<SKU>` on the order, else on the container) other than the one it presents (label `face`):
  *Face Turn Base Time* + *Face Turn Time* per step between adjacent faces (*Faces*, 4 = quarter turns), then *Line Time*.
  The pieces become new items of the SKU inside the order container; the container's labels keep its remaining stock.
  A container goes back by the returns output once no line of the current order — or of the next one, already waiting
  in a queue in front — needs it, so one presentation can serve several lines (pile-on).
- **Calling its containers** (*Call Ahead* `callAhead` > 0, source containers; 0 = take what comes): the station asks
  for the containers its lines need instead of waiting for them. Wire *Call From* (the stock list the storage publishes),
  *Call To* (the first approach place, which pulls from that list and then takes only what is called) and *Waiting
  Orders* (the order queue in front; the build refuses a call without the three). For the first line of the current
  order — then of the next *Call Orders Ahead* waiting orders (`callOrdersAhead`, default 1) — that no container present
  or called holds, it calls the listed container with that SKU the storage scores best from *Call To* (its
  `retrievalScore`; ties: the one serving more uncovered lines), while fewer than `callAhead` are called and not yet
  presented. A call needs no free place at *Call To*: `callAhead` alone is the station's pipeline, the carriers wait
  under their loads before a full approach. ⚠ Calls are not sequenced: a container called for a later order can reach the
  bay first and go back unused, so keep `callOrdersAhead` small.
- **A put wall** (*Open Orders* `openOrders`, default 1; source containers only): the station holds up to that many
  orders open at once, each in its own container on a put-wall cell (the model's bins), and picks every line of any
  open order the presented container serves — *Open Order Rule* `OldestOrder` (default) or `NearestCompletion` (the
  order with the fewest lines left) chooses which. An order whose last line is picked goes through the station's own
  process and leaves; orders leave in completion order. Its `stay_avg` is the order cycle time at the station, and
  `lines_per_presentation` shows how much each container presented served (eight open orders: about four lines a pod
  in the AMR warehouse example). *Hold Cell Until* (`holdCellUntil`): an element downstream — the queue complete orders
  wait in for a packer — until whose exit a complete order keeps its cell; it counts as open and stays drawn on its
  cell, so no new order takes a cell that still shows a complete one. *Cell Lights* (view): the model's per-cell lights
  (`PutLight_k`, `CompleteLight_k`, names set by *Put Light Nodes* / *Complete Light Nodes*) show the cell being put to
  and the complete orders waiting. *Cell Label* (`cellLabel`): each open order goes to the cell its label names (`side`
  = 0 / 1 for two put places); an order whose cell is taken waits although another is free.
- **Batch totes as sources** (`subItemStock`): a source container's pieces (its sub-items, by type) count as its stock
  besides its `stock_<SKU>` labels, and a line moves those pieces into the order — a put wall or a packing bench serving
  from the batch totes a goods-to-person station filled.
- **Pickers per line** (*Line Resources*, `lineResources`, off by default; source containers): each order line — its
  turn and pick — takes the station's process resources (`processBy`) for the line, so a goods-to-person picker or a
  put-wall putter shows the station's processing share as its utilisation. Throughput does not change.

## Stacker

Builds stacks at `positions` positions and releases each as **one new compound item** (type `stackType`). One pick
point, one cycle at a time (`cycleTime`, or a crane team).
- Three ways to model who stacks: nobody in particular (no cycle time: the items fall on their stack); an **automatic
  stacker with its own gantry** — the *Stacker with Gantry* variant, the stacker at the end of a cutting line, its cycle
  time animated by the gantry; or **the hall crane**, which also serves other stations — the Stacker's *Crane* mode
  with a crane team (it travels, picks and places each item and other stations compete for it).
- To sort items by type into separate buffers without making stacks, route them to queues instead (no Stacker).
- Position choice (`selectionRule`): FirstNotFull, RoundRobin, ByLabelIndex, ByKey (one open stack per key).
- A stack is released when full (`capacity`), when the next item would exceed `maxHeight`, when forced, or when the
  waiting item cannot be placed (the blocking or oldest open stack closes, possibly partial; not with *Release Partial When Blocked* off).
- A timed release: a reaction's *Release* action on the Stacker closes every open stack (or the one on a position) even
  if partial — at the carrier cut-offs with the clock signal *At Times*, or on any signal. Without one, open stacks stay
  at the end of a run.
- The new item copies the first item's labels and adds `stackCount`, `stackHeight`, `stackKey`, `stackReason`…, and its
  own height in `heightLabel` when known; downstream counts it as 1 while the stacker counts the items.

## Separator

The inverse of the Combiner. Holds `capacity` items (default 1) and works on them **one at a time**, in order of arrival; after `processTime` (optional) each one
leaves:
- **Unpack** — as its contents: a container (a pallet, a tote, what a Combiner in batch mode made) whose contents are
  its sub-items. They leave together in `unpackOrder` (FIFO = the order they were put in, LIFO = the top of a stack),
  then the empty container: to `emptiesDestination` when set (keeping its type and labels), else through the next
  elements after its contents. The empty container frees its place as soon as it has gone to the `empties` port (it
  waits there outside the capacity) — as the Line-Side Unpacker with `emptiesUseCapacity = false`; there is no switch.
- **Split** — as `splitQuantity` items (itself included): copies with its type and labels.
- Results: input = containers + pieces (Unpack) or items + copies (Split), output the same; `released`,
  `carriers_emptied` / `split_copies`; the port appears as `<name>/empties`.
- View: during the process time the contents travel off the container to `piecesPosition`.
- ⚠ It never pushes to a full element: BLOCKED while ready pieces wait.

## Line-Side Unpacker (Intralogistics)

The point at an assembly line where carriers (wagons, totes) are emptied — a Separator that unpacks piece by piece as
the line takes them. Holds `capacity` carriers; each piece after `pieceTime` (optional), `changeTime` (optional)
before each new carrier — not before the run's first one unless `changeTimeFirst` (a handling time for every carrier);
`copyCarrierLabels`.
- The empty carrier leaves to `emptiesDestination` (e.g. the queue a milk run collects from); with
  `emptiesUseCapacity` (default) it keeps its place until it has left, as an empty wagon waits to be collected.
- Results: as the Separator's, plus the line-side stock: `pieces_avg` / `pieces_min` / `pieces_max` (pieces held).
  Its content counts the carriers and the pieces in them together (so it can exceed `capacity`, which counts carriers);
  the diagnosis shows `carriers` and `pieces` apart.
- ⚠ Pull-driven: BLOCKED while a ready piece waits.

## Call-Off Point (Intralogistics)

A reporting point on an assembly line's feed: each passing vehicle gets its sequence number and, for every **call-off
family** (e.g. one per part to supply in sequence), an order goes out of the family's port to where the part is prepared
(a kitting queue, a sequencing station).
- A family: an order type, a quantity per vehicle, an optional condition on the vehicle (`item.model == 'K9'`), and the
  reference label of the part, drawn from a choice table per position (`R1:0.3|R2:0.7`, the element's own stream).
- The vehicle passes on unchanged (label `vehicle` = its sequence number); orders carry the same number, so the line can
  check the parts arrive in sequence.

## Paced Line (Manufacturing)

An indexing assembly line: `positions` pitches, an index every `takt`; vehicles enter at the first pitch and leave from the
last. **Stations** at given positions are fed at line side (each through its own port, a buffer of `portCapacity` parts) and
fit one part to the vehicle at their position at each index.
- If a station has no part when the line should index, the line stops (STARVED) until the part arrives; a station can
  also emit its own call-off when a vehicle reaches a position (call-off at the line).
- A part fitted to the wrong vehicle (match label) or of the wrong reference counts as a mismatch.
- Results: `index_count`, `empty_pitches`, `starved_time`, `line_stops` / `line_stop_time` (per station port too),
  `fitted`, `mismatches`.
- A station can also **work** on each vehicle (`workTime`, an expression reads the vehicle) with **operators** of a team
  (`operators`, `crew`): the line indexes only once every station's work is done — `work_stops`, `work_stop_time`; the
  operators' utilisation is the team's; walking operators go to the station's own place beside its pitch. Switch off
  **Fits Parts** for a station that only works.
- ⚠ Stops of the line pause the takt; a blocked exit (the next element full) holds the line.

## Resequencing Bank (Manufacturing)

Parallel lanes (`lanes` × `laneCapacity`) that restore a planned sequence — the selectivity bank between paint and final
assembly. Items carry their planned number (`sequenceLabel`, default `seq`) and, optionally, a group (`groupLabel`: a
colour).
- **Entry** (`laneRule`): *Sequence Fit* keeps the order per lane; *Same Group Tail* joins the lane ending in the same
  colour; *Shortest* is a plain bank.
- **Release:** the expected number leaves as soon as it is at a lane front; a body already behind it (back from repaint)
  leaves at once. When the expected number is missing the bank waits — until it is full, or the oldest front has waited
  `maxWait` — then releases the same colour as the last body, else the lowest number, and goes on from there.
- **Colour sorting** (*Release Rule* = *Group Runs*, `releaseRule`; with *Same Group Tail*): the bank forms colour blocks
  instead — whenever the next element takes a body it sends the colour of the last body again, up to *Max Run* bodies
  (`maxRun`, 0 = no limit), else the colour with the longest run waiting at the lane fronts; a body that has waited
  `maxWait` at its lane front goes first (the wait includes time the next element was busy: set it above the usual
  wait, or the blocks break up). Its adherence to the plan is low by design; `group_run_avg` measures the blocks.
- Results: `released_in_sequence`, `out_of_sequence`, `sequence_adherence` (share in sequence), `group_runs`,
  `group_run_avg` (bodies per colour block).
- **Drawn as conveyor lanes** (*Lane View* = Conveyor, `laneView`; view only, results unchanged; the Automotive *Colour
  Bank* preset): bodies roll up their lane at *Lane Speed* (`laneSpeed`, metres per time unit) and come in square to the
  lanes, across a transfer half a pitch behind their tails. Give the next element's ride-in `motion` *Square* so the body
  leaves its lane front square to it too.

## Sequencing Station (Manufacturing)

Fills carriers (wagons, totes) with one piece per call-off order, in the order sequence, lot by lot: it waits for a lot of
orders, takes an empty carrier, and for each order picks the piece of its reference (pulled on demand from a list, e.g. pick
faces, or fed by links), with an operator per carrier or per piece. Gaps (an order with no piece) and stock-out waits are
counted; the full carrier leaves with its pieces as sub-items (a Line-Side Unpacker at the line empties them).
- Results: `carriers`, `pieces`, `gaps`, `stockouts`, `stockout_time`, `order_wait_avg` / `max`, `lot_wait_avg`,
  `orders_waiting_avg`.

## Storage System and Storage Rack

Lanes of stored units with an access rule (`Direct`, `Lifo`, `Fifo`) and a SKU rule (`SingleSku`, `Mixed`); the rack
presets (*Pallet Rack*, *Carton Flow Rack*, *Floor Storage*, *Drive-In Rack*, *Push-Back Rack*) set them. The *Location Policy* picks the lane of each load: *First Available* (the default), *Closest
Spot* (the nearest to where the load comes in), *Random*, *Dedicated By Sku* or *Score* (below); *Relocation Policy* does it for the loads moved out of the way.
- **The rack's layout** (*Bays*, *Slots Per Bay*, *Levels*, *Depth*, the pitches) generates its lanes, named
  `B{bay}_S{slot}_L{level}`: *Levels* counts every load level, the ground one included (level 0 on the floor with
  *Ground Level*). After changing it in the inspector, press *Rebuild Storage Locations* (a run warns when the lanes do
  not match the layout); the agent commands rebuild at once. A lane's own transport node is kept by its id.
- **Put-away by the transport team** (*Put-Away By Transport*, on by default): with a transport team, each load waits
  at the storage's location (*Inbound Capacity* of them, 1 by default; the next one stays upstream) until a member carries it to its
  lane; it is in stock — retrievable, listed — once placed. Off, or without a team: put-away is instant. The initial
  stock of a base-stock replenisher is placed at once.
- **Physical dimensions** (*Physical Dimensions*, off by default): a load goes only where it fits —
  its labels `length` (along the lane), `width` (across) and `height` (names in *Length / Width / Height Label*)
  against the room of a position (a rack: the slot width × the slot depth, under the next level's beam; the top level
  and floor cells are open above; a listed lane: its *Slot Size*). A load without a label is not checked on that side;
  one load per position.
- **Store or pass-through** (*Release After Dwell*, off by default): off, the storage is a store — a load leaves only
  when something pulls or retrieves it, so a storage connected straight to a sink fills up and sends nothing. On, it is
  a pass-through rack: each load is released to the output connection once it has stayed *Minimum Dwell
  Time* (fetched by the transport team if there is one), one at a time, and waits at the storage's location until the
  receiver takes it. When carriers take them (a milk run, a transport team on the connection), every due load is
  offered at once and keeps its place in the rack until its carrier loads it, so a train can load a full tour.
- **Initial contents** (*Contents From*, a Data Table; empty = it starts empty): the stock at time 0, one row per load —
  its `lane`, its `position` in the lane (1 = stored first: the bottom tier of a stack, the far end of a deep lane;
  without the column, the row order), its `type` and any label columns (a ship's bay plan, a yard's stock). The loads
  count as input and content from time 0, not as put-aways; each run starts with them again. A table that does not fit
  (an unknown lane, a position past the lane's places or taken twice, too many loads, two types in a single-SKU lane, a
  load larger than its position) stops the build naming the rows. *Initial Item Prefab* gives them a look (else a box
  of *Initial Item Size*). An experiment compares stocks with files as levels (`Storage.contentsFrom=A.csv|B.csv`).
- **Work sequence** (*Work Sequence*: a data table; none by default): a crane serving the storage by a list — a quay
  crane's discharge and load list. Each row names the member of the transport team, the kind (`retrieve`, `store`,
  `relocate`, `pause`), the load's id and, for a store or a relocate, its lane; each member works its own rows in order.
  Discharges go to a Queue that rides on the crane (its platform, below); a load comes in only when its row is due (feed
  it from a Queue that offers *Any Accepted*, so boxes that arrive out of order pass one another). The crane waits in
  `STARVED_VEHICLE` while its platform is full or its next load has not come. *Dual Cycle*: a discharge and a load per
  crane cycle; *Look Ahead* with *Look Ahead From*: the next loads are fetched ahead from the yard. Results `moves`,
  `dual_cycles`, `hatch_moves`, `ship_turn`. A sequence may retrieve the loads of the *Contents From* table.
- **Stock as a list**: connect the storage to a model list (push) and let elements pull from it with a query (e.g.
  `sku == A`). A pull retrieves the matching unit — the units in front are re-homed first — and the storage's transport
  team carries it **to the puller's location**. A pull that cannot start yet (its lane being dug, no room for a unit in
  front) waits and starts when a retrieval ends.
- Retrieval from code (`RequestRetrieval`) works the same way and delivers at the storage's own location (or a point
  it names); it skips units a puller has reserved. With a *Retrieval Score* it takes, among the matching units, the one
  whose lane scores highest (e.g. `-lane.distance`: nearest the point it is delivered to).
- **Score policy** (*Location Policy* = Score, *Placement Score*): an expression per candidate lane, the highest wins —
  `-lane.distance` (nearest the load's arrival point, along the network), `-lane['to:Pick1']` (nearest a named node),
  `top.sku == item.sku ? 100 : 0` (onto its own SKU). An ABC slotting is such a score:
  `item.class == 'A' ? -lane.distance : lane.distance`. The full list of what it reads: the expressions page.
- **I/O points** (*Io Nodes*: a node and a side each): loads come in and go out at the point whose side is their `side`
  label, else at the first one; none = the storage's location.
- **Delivered to the lane** (*Deliver To Lane*, off by default): carriers bringing loads drive straight to the lane chosen
  when they set off (its place reserved), and a retrieved load carried out by the transport team is collected in its
  lane — one lane of capacity 1 on its own node per cell models shelf pods on an AMR floor.
- Moves are timed by the storage's transport team when lanes have nodes (its *override load times* set the load /
  unload of each move); with a team travelling straight (the default) every lane without a node gets one at its own
  position. *Lane Access Offset* (0) says how far in front of the lane a person or a forklift stands. ⚠ One move at a time per retrieval.
- **AS/RS**: a rack whose transport team is the *Stacker Cranes* preset, the crane placed in the aisle along the rack
  face (its +Z along the aisle): the mast runs along the aisle, the carriage rises to each slot, the forks reach in.
- **Shuttle AS/RS (a shuttle per level)**: a lane grid stacks `countY` levels `pitchY` apart and gives its lanes named
  values (`properties`, e.g. `aisle=1`); lane scores read `lane.level`. A team requirement `level == lane.level`, with
  members whose property `level` is their level, binds each shuttle to its level's lanes; `placementFilter` keeps
  put-aways on their level. *Inbound Per I/O Node* (`inboundPerIoNode`) counts the inbound room at each I/O point (a
  level's in-buffer), and `reserveExit` makes a retrieval start only with a place reserved where its routing sends it (a
  level's out-buffer): shuttle → level buffer → lift, the lift a team with room for two (*Rounds*, *One Drop*).
- **Calls delivered through the output** (*Publish To*, `publishTo`: a model list): the storage publishes its stock
  while keeping its output connection, so a load a station calls (or a lane pulls) leaves the modelled way — out-buffer,
  lift, conveyors — with the caller's name written on it (`callerLabel`, default `dest`) for the routing on the way. The
  caller's place stays promised until the load arrives.

## Pick Face (Intralogistics)

The picking location of one SKU (`sku`): up to `positions` unit loads — the front one open, the others in reserve — and
**single pieces** out, front load first. A load's pieces are its sub-items; loads and pieces carry the label `sku`.
- Pieces leave through the next element while it accepts them, or to a model list where stations pull them by query
  (`sku == X`).
- The emptied load leaves to `emptiesDestination` (none = discarded and counted) and the next load opens.
- **Replenishment (kanban)**: when loads held + on order ≤ `reorderPoint` it orders `reorderQuantity` loads and accepts
  that many from its input — typically a pull from a storage's published stock (the forklift brings them). Default: one
  position, reorder point 0 (a kanban of one); one open + one reserve load = positions 2, reorder point 1.
- `startFull` creates its loads at the start (`piecesPerLoad` each); otherwise it orders at time 0.
- **Size from the model**: with `sizeFromModel` (default on) the loads it creates get the size of `loadPrefab`, and the
  pieces of every load it opens (also loads brought from a storage) the size of `piecePrefab` as it lays them (turned by
  `pieceRotation`) — labels `width`, `height`, `length`, only where none is set: a label always wins.
- STARVED while it has no piece; results `pieces`, `stockouts`, `loads_received`, `loads_ordered`, `carriers_emptied`.

## Base-Stock Replenisher (Intralogistics)

A source of unit loads that replaces what has been consumed, by the truckload.
- SKU table (`sku`, `piecesPerLoad`, `initialLoads`; optional `unitsPerPiece`, `reorderPoint`, `initialOnOrder`): inline or from a CSV / Excel file anywhere (read when the scene is
  extracted). `initialLoads` are stored at time 0 in `initialStockTarget` (default its first next element).
- Consumption = every retrieval from the storages it `observe`s (a load each; default: the storages it delivers to) and
  every piece picked at the Picking Stations in `observePicks` (a stock unit each; a load holds `piecesPerLoad` ×
  `unitsPerPiece` units, and `unitsPerPiece` > 0 labels each piece `units`). Per SKU, base stock (each load consumed
  is reordered) or, with *Use Reorder Point*, a reorder point: a load is requested whenever stock on hand + on order
  falls to `reorderPoint`. Each time `truckloadSize` loads have been requested it orders a truck with exactly those
  loads, arriving after `leadTime`; `initialOnOrder` loads are already on order at the start.
- *Draw Pieces*: each load is drawn with its pieces on it (layers, the next to leave on top), so an unpacker takes them
  off one by one.
- Trucks are unloaded only within `unloadingWindows` (e.g. `Mon-Fri 06:00-22:00`, the model calendar; OFF_SHIFT
  outside), one load at a time, or carried by its transport team (the same forklifts as the storage, if wished).
- **Size from the model**: with `sizeFromModel` (default on) its loads get the size of `loadPrefab` (labels `width`,
  `height`, `length`) — what a storage with physical dimensions checks; use a prefab that shows the full load (e.g.
  `PalletLoad_Cartons`), not the empty pallet, when the height matters.
- Results `trucks_ordered` / `received` / `unloaded`, `loads_released`, `lead_time_avg` / `max`, `unload_time_avg`,
  `consumed`, `backlog`.
- ⚠ A base-stock policy only: no reorder point on the warehouse total, no forecast, no supplier capacity.

## Milk Run (Intralogistics)

A vehicle that carries **several carriers per trip on fixed tours** — a tugger train with wagons — driven by the
members of its transport team (each member is one train: *Trains* runs that many at once, the team needs as many
members; the Tugger Train preset places no team — add one and set *Transport By ▸ Team*). It is not in the item flow:
it is the output of the origins it serves and the input of the destinations, so their statistics are as usual.
- **Empties**: a stop's *Empties Origins* are the **queues the empty carriers wait in** at the stop; the element that
  empties them (a Line-Side Unpacker, a Separator) sends them there through its *Empties Destination*. Listing the
  unpacker itself, or any element whose output already goes on, is a build error: the train would take over its output
  (the unpacker's pieces with it).
- **Fixed tours**: stops (with the empties to collect there), flows (origin at the depot → stop → destination, an
  optional filter, a maximum per tour), tour types (flows + stops in order) and a pattern (A, B, B…, or on demand). It
  leaves when the departure rule says: ready (any / all flows have a carrier and room at the destination; a minimum per
  tour, optional flows, a maximum wait), every N minutes or a timetable, or a combination. At each stop it unloads, then
  collects empties; back at the depot it unloads the empties.
- **On demand** — a shuttle or a lift that goes where something waits, with no fixed tour — is not a Milk Run: give a resource team a
  *Capacity* and *Rounds* ([Resource_Primitives.md](../../Assets/Docs/Resource_Primitives.md)).
- Leg times per leg, or the team's travel model (network, matrix, axes); load / unload times per flow or the team's.
- Results: `tours` (and per type), `tour_time_avg` / `max`, the four stages, `departure_wait_*`, `delivered` (and per
  flow), `empties_returned`; distances are its team's.
- ⚠ A queue that feeds it holds its carriers (PROCESSING) while they wait for the train: waiting for a puller is not
  blocked.

## Cross-Belt Sorter (Intralogistics)

A loop of carriers at one speed that takes each item to the chute of its label. The preset *Cross-Belt Sorter* places it with the belt that feeds it. It is given by its size, and its look follows:
the straights and the curves of the loop, the distance between carriers (`carrierPitch`), `speed`, where items get on (`inductionPosition`) and the chutes.
- An item gets on only when a free carrier passes, and leaves at the chute whose number is in its label `route`. The first of its *Next Elements* is chute 1, the second chute 2…
- A full chute does not stop the loop: the item goes round again. After `maxRounds` rounds, or with the label `nodest = 1`, it goes to the reject chute (*Reject To*).
- A chute holds what fits in its length. With no length (`chuteLength = 0`) the items go from the carrier straight into the next element.
- ⚠ Nobody takes items from a sorter: put a Queue or a Stacker after each chute, and let the team work there.
- Its results are those of its parts: `Sorter_Chute07.input`, `Sorter_Reject.input`.

## Flow elements (Continuous)

For what flows — milk, pulp, a slurry, grain — in place of items. They have rates and levels, not queues, and they live with the rest of the model in one run. Three of them join both worlds.

| Element | In one line |
|---|---|
| **Flow Source** | Supplies material at up to its rate; with a quantity, until it is empty |
| **Flow Sink** | Takes material at up to its rate |
| **Tank** | Holds material: it fills and empties, and its levels raise signals |
| **Flow Station** | A continuous unit (a pasteuriser, a washer): a maximum rate, what it holds inside, a yield |
| **Flow Split** | One stream into several, by fractions or by priority |
| **Flow Merge** | Several streams into one: freely, by a recipe or by priority |
| **Flow Discharge** | Items become flow: a tanker is poured, and goes on empty |
| **Flow Batcher** | Flow becomes items: a batch is collected and leaves as an item |
| **Flow Filler** | Flow fills items: each container up to its capacity |

Their settings, how to connect them and what they measure: [Continuous_Processes.md](../../Assets/Docs/Continuous_Processes.md).

## Agenda (healthcare)

Books every arriving patient into the first free **slot** at least `leadDays` ahead (`sessions`, `slotMinutes`,
reserved slots for priority patients, overbooking) and releases them at the slot time.
- ⚠ It never refuses an arrival, and booking ignores the next room's capacity.
- Priority comes from the **label** `priorityLabel`, not from the item's priority field.
- Labels set: `appt_time`, `lead_time`, `no_show`, `rescheduled`. ⚠ A no-show patient still leaves the agenda,
  labelled `no_show = 1`: route on it.
- The release is at an absolute time: a stop does not delay it.

## Erection Dock (shipbuilding)

Erects blocks on a hull that stays in the dock (`capacity` erection fronts), by sequence (`erect_seq`) or by
precedence (`erect_after`); when `expectedBlocks` are erected a new `Ship` item leaves with the blocks.
- ⚠ A block needs a numeric `block` label; one that is not erectable yet is refused and stays upstream — feed the dock
  through a queue with `AnyAccepted` or a list, never a FIFO queue.
- Erected blocks are at rest (not waiting) and count in the makespan.
- Results: `blocks_erected`, `steel_erected` (t, from the blocks' `weight` label), `hulls_erected` (1 = a whole hull; needs
  `expectedBlocks`) and `starved_time` (time a begun hull stood still waiting for its next block).
- For the erection curve, add a model KPI such as `steel_erected = stat('Slipway', 'steel_erected')`, set the clock's *Series Interval*
  and draw it as a line chart. With *Record Timeline* the *jobs* timeline has a row per block, named by its number (`Block 7`): filter
  its items with `Block *`. The example `Block_Process` has both charts on its Dashboard.
- In the Results tab the wheel zooms the *Timeline* in time, a drag or the *Times* slider moves it and a double click goes back to the whole run.

## Tools

What has no place in the flow of items. In the Library, the teams, the networks and the grids are in *Resources & paths*; lists, downtimes, reactions, data tables and dashboards under *Tools*. The clock comes with the scene, the
experiments have a tab of their own in the SimuLean window, and what is only seen is in *Settings ▸ Run-time views*.

| Tool | What it is for | Read |
|---|---|---|
| **Resource Team** | People, vehicles, robots or cranes that the elements ask for, to process (*Process By*) or to carry (*Transport By*). They travel in a straight line (the default), on a network, by a matrix, on a grid round obstacles, by axes (a crane) or with no travel time | [mechanics.md](mechanics.md#resources), [Resource_Primitives.md](../../Assets/Docs/Resource_Primitives.md) |
| **Transport Network** and its nodes | The tracks where vehicles drive, with their traffic | [Road_Networks.md](../../Assets/Docs/Road_Networks.md), [Traffic_Zones.md](../../Assets/Docs/Traffic_Zones.md) |
| **Travel Matrix** | The distance between each two places, for a team that travels by it | |
| **Walk Grid** | The floor where people walk round what is in the way | |
| **Runtime NavMesh**, **Travel Calibration** | Members moved by Unity's physics, and their measured times made into a model for runs without a scene | |
| **List** | Items that wait for whoever chooses them, with an order and a query | [mechanics.md](mechanics.md#lists) |
| **Downtime** | Failures, maintenance, shifts and timetables | [Downtime_And_Calendar.md](../../Assets/Docs/Downtime_And_Calendar.md) |
| **Reaction** | When this happens, do that: a signal, a condition and some actions | [Signals_And_Reactions.md](../../Assets/Docs/Signals_And_Reactions.md) |
| **Data Table** | Data of the model: rows, a CSV or Excel file, or a query | [results-and-data.md](results-and-data.md) |
| **Block Breakdown** | Shipbuilding: the blocks of a ship and their order | |
| **Simulation Clock** | The clock of the run: its time unit, its length, its seed | [Optional_Runtime_Tools.md](../../Assets/Docs/Optional_Runtime_Tools.md) |
| **Experimenter**, **Optimizer** | Compare scenarios, or search for the best values | [Headless_And_Experiments.md](../../Assets/Docs/Headless_And_Experiments.md) |
| **Dashboard** | Charts that are drawn while the model runs | [results-and-data.md](results-and-data.md#making-a-chart) |
| HUD, recorder, signs, labels, floor zones, traffic and footfall maps | What is seen; they do not change a result | [Optional_Runtime_Tools.md](../../Assets/Docs/Optional_Runtime_Tools.md) |

A new **Resource Team** has no member until you add one. Its members walk at `speed` (1) and take one load a trip; with a *Capacity* and *Rounds* they take several. A team chosen by its kind has its look and a real speed:

| Kind | Presets |
|---|---|
| People | *Operators*, *Bed Porters*, *Stretcher Porters*, *Wheelchair Porters* |
| Vehicles | *AGV Fleet*, *Forklifts*, *Pallet Trucks*, *Mobile Robot Fleet*, *Lorries*, *Map Lorries*, *Baggage Tractors*, *Baggage Trains*, *SPMT Transporters* |
| Cranes | *Hall Cranes*, *Stacker Cranes*, *Goliath Cranes*, *Level-Luffing Cranes* |
| Robots | *Gripper Robots*, *Vacuum Robots*, *Welding Robots*, *Welding Gantries* |
| What is only counted | *Token Pool*, *Equipment Pool* |

## Presets: which element each one is

A preset is one of the elements above with a 3D model and usual values. It behaves, and is measured, as its element. The *Templates* place several at once: open their group in the Hierarchy to see them.

| Preset | Element |
|---|---|
| **General** | |
| *Conveyor*, *Accumulation Lane* | Length-Limited Lane |
| *Transfer Conveyor* | Delay |
| *Stacker with Gantry* | Stacker |
| *Operator Workstation*, *Inspection Bench* | Multi-Server with its operator |
| **Manufacturing** | |
| *CNC Machine*, *Paint Booth*, *Inspection Station*, *Weld Positioner* | Multi-Server |
| *Assembly Bench*, *Palletizer*, *Tote Packer* | Combiner |
| **Intralogistics** | |
| *Tugger Train* | Milk Run |
| *Line-Side Rack* | Separator that splits each bin into kits |
| *Shelf Pods*, *Pod Storage Field*, *Pod Picking Station*, *Pod Approach Cell*, *Pod Replenishment Station* | Source, Storage System, Picking Station, Queue, Multi-Server |
| **Healthcare** | |
| *Patient Arrivals*, *Clinic Agenda*, *Discharge* | Source, Agenda, Sink |
| *Home Waiting List*, *Waiting Room*, *Waiting Line* | Queue |
| *Consultation Room*, *Triage*, *Diagnostic Test Room*, *Remote Report* | Multi-Server |
| *Home Test*, *Treatment at Home* | Delay |
| The furnished rooms, bays and wards (*Small Waiting Room*, *Majors Bay Row*, *Ward Bed Row*…) | Queue (the waiting rooms) or Multi-Server, with its staff |
| **Shipbuilding** | |
| *Steel Stockyard*, *Profile Rack* | Storage Rack |
| *Plate Cutting*, *Sub-Assembly Cell*, *Turning Station*, *Outfitting Station*, *Blasting & Painting Hall* | Multi-Server |
| *Sub-Block Welding*, *Block Assembly Bay* | Combiner |
| *Sub-Block Yard*, *Block Yard* | Queue |
| *Slipway*, *Building Dock* | Erection Dock |
| *Launch* | Sink that keeps its items |
| **Roads** | |
| *Road Network*, *Road Deliveries* | [Road_Networks.md](../../Assets/Docs/Road_Networks.md) |
| **Continuous** | |
| *Process Tank*, *Process Silo*, *Pasteuriser*, *Rotary Filler*, *Splitting Tee*, *Joining Tee* | Tank, Tank, Flow Station, Flow Filler, Flow Split, Flow Merge |

The presets of the *Automotive*, *Ports* and *Airport* packs and the modules of the AMR warehouse are in the [recipes](recipes.md#warehouse-and-line-supply).
