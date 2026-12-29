# Topic: warehouse and line supply

Read after the core ([workflow.md](../workflow.md)) when the model stores loads, picks pieces, replenishes stock or
supplies a line by a train. Teams, travel and home nodes: [resources.md](resources.md). Every recipe gives the exact
keys; `simulean_types type=…` adds the fields' `help` notes.

## The pattern

Replenisher → storage rack → stock list → pick faces → packing (a Combiner) → depot queues → milk run → line-side
unpackers → the line. Empty carriers go back the other way through queues the train collects from.

## Storage rack and its lanes

`simulean_add_element type="Pallet Rack" name=Rack` (also Carton Flow Rack, Floor Storage, Drive-In Rack, Push-Back Rack;
component `UnityStorageRack`). These are presets of one type, **Storage Rack** (`simulean_types` shows `variantOf`): a
preset places a Storage Rack with its `style` and a starting layout (Pallet Rack: 3 bays × 3 slots × 4 levels);
`simulean_types type="Storage Rack"` lists the fields, and placing `Storage Rack` itself gives the bare type.

- **Layout:** `style`, `bays`, `slotsPerBay`, `levels`, `depth` (positions per lane), `unitsPerLane`, pitches
  `bayWidth`, `slotWidth`, `levelHeight`, `slotDepth`, `groundLevel`. **`levels` counts the ground level:** lanes are
  `B{bay}_S{slot}_L{level}`, **every index 0-based** — the first lane is `B0_S0_L0`, the last of 3 bays × 3 slots × 4
  levels `B2_S2_L3` (floor storage `B{bay}_R{row}`). Setting any layout field through `simulean_set` **rebuilds the
  lanes at once** (the answer's `rebuilt` gives the lane ids); `simulean_apply` rebuilds them once the whole list has
  run, or before the first `lanes[...]` set of that rack in the list, so a layout and its lanes can go in one `apply`.
  A lane's own `node` is kept by its
  id. In the inspector, press *Rebuild Storage Locations* (`simulean_invoke object=Rack action=Rebuild`); validate warns
  about stale lanes.
- **Lanes by id:** `lanes[B0_S0_L0].node` sets one lane, `lanes[B0_*].node` every lane of bay 0 (`*` any text, `|`
  between patterns: `lanes[B0_*|B1_*]`, `lanes[*]` all); the answer gives `matched` and the `items`. With one node per bay:
  `{"op": "set", "object": "Rack", "key": "lanes[B1_*].node", "value": "N_Bay1"}`.
- **Where moves go:** the rack's `location` (a Transport Node) is its **inbound point**: every put-away starts there,
  so it is the dock where the trucks unload, not the rack's own place (the replenisher's `location` does not set it).
  It is also where a lane is unless `lanes[i].node` says otherwise; with one node per bay, set `location` to the dock
  and each bay's lanes' `node` (`lanes[B1_*].node`). Give the team load / unload times or real distances, else a move
  takes no time (validate warns); which load time wins: [resources.md](resources.md) *Load and unload times*.
- **Who moves:** `transportBy.team` (forklifts on a `Network`); `putAwayByTransport = true` also carries the put-away.
  **A load a pick face (or any puller) pulls from the stock list is carried by the rack's `transportBy` team** — from its
  lane to the puller's `location`; the puller needs no team of its own.
- **Where a load goes:** `locationPolicy` = `FirstAvailable`, `ClosestSpot`, `Random`, `DedicatedBySku`
  (`dedicatedSkuMappings[i]`: `sku`, `laneId`) or `Score` with `placementScore`, an expression per candidate lane, the
  highest wins: `-lane.distance` (nearest the load's arrival point, along the network), `-lane['to:Pick1']` (nearest a
  named node), `top.sku == item.sku ? 100 : -lane.count` (with its own SKU), an ABC class
  `item.class == 'A' ? -lane.distance : lane.distance`. Reads `lane.free`, `count`, `capacity`, `x` / `y` / `z`, `id`,
  `node`, `top.<label>` (the load at the face) and the load's labels. `retrievalScore` (same reads; `lane.distance` from
  where the load is delivered) chooses among the matching loads of a programmatic retrieval; with `scorePulls = true` also
  for a pull of the published stock, from the puller's location (`-lane.distance`: the pod nearest the requesting
  station; ties keep the list's order).
- **A store or a buffer that lets go:** a Storage keeps its loads until something asks for them: a pull from the list its
  stock is published to (`publishTo`, or `sendTo = List`) or a work sequence. To pass every load on to its Next Element after a time,
  `releaseAfterDwell = true` and `minimumDwellTime` (0 = at once); `simulean_validate` warns of a Storage with a next element and
  none of these.
- **Several I/O points:** `ioNodes[i]` (`node`, `side`); a load whose text label `side` (`ioSideLabel`) matches a point's
  side comes in and goes out there, else the first point; none = the rack's `location`.
- **Many lanes without nodes (a container block, a ship's bays):** `laneGrids[i]` lays out `countX` × `countZ` lanes
  from the first lane's `x` / `y` / `z`, `pitchX` / `pitchZ` apart (`yaw` turns the grid), ids from `pattern`
  (`B{z:2}R{x:2}` → `B07R12`), with `capacity`, `access`, `sku`. **`lanePoints = true`** gives every lane without a
  `node` its own point (`lane:<storage>:<lane>`) at its position, so a crane travelling by `Axes` (or `Straight`) goes to
  each lane — no Transport Node per lane. On a scene's Storage System: `laneGrids[i].origin` (the first lane, in the
  storage's own frame), `countX` / `countZ`, `pitchX` / `pitchZ`, `yaw`, `capacity`, `access`, `sku`, and `lanePoints`.
- **Multi-level racks, one shuttle per level (a shuttle AS/RS):** a grid's `countY` levels `pitchY` apart (its pattern
  holds `{y}`: `A1L{y:2}S{x:2}`), numbered from its `level` (default 1); `properties = "aisle=1"` gives every lane named
  values (a listed lane: `lanes[i].level`, `lanes[i].properties`). Lane scores read `lane.level` and `lane.aisle`. Bind
  each member to its level: give the members `level = k` (`members[i].properties`) and the storage the requirement
  `transportBy.requirements[0].query = "level == lane.level"` — an unquoted `lane.x` / `item.x` / `origin.x` /
  `destination.x` on the right compares with the move being served (the lane it works at, its load…). Keep the loads on
  their level with `placementFilter = "lane.level == item.level"` (put-aways and blockers moved aside), and
  `laneLabels = [level]` writes the lane's level on each load as it is placed (its routing reads `item.level` later).
- **Two stages: shuttle → level buffer → lift.** One in-buffer per level (a Queue at the level's end, connected to the
  storage) and the storage's `ioNodes` one per level (`side = k`, `ioSideLabel = level`): with
  `inboundPerIoNode = true` the `inboundCapacity` counts at each level's I/O node, so a level waits only for its own
  shuttle. One out-buffer per level (connected from the storage, each with its `location`) and `reserveExit = true` with
  a routing such as `outputStrategy` Expression `item.level - 1`: a retrieval (or a pass-through release) starts only
  with a place reserved in its level's out-buffer, and the shuttle carries the load to that buffer (not to the
  storage's location). The lift is a team of one (`travel = Axes`, `axisSpeed` only in y, `capacity = 2`,
  `rounds = SamePickUp`, `oneDrop = true`): it takes a second load only from the same place for the same destination — one
  level per trip. The in-spur and the out-buffers are carried by it (`transportBy.team`, `offerOrder = AnyAccepted`): the
  in-spur is connected to every in-buffer and routed by level (`item.level - 1`), each out-buffer to the out-spur. A buffer the
  shuttle fills at one end and the lift empties at the other has two nodes: `location` where loads are brought,
  `pickupLocation` where they are taken from. To draw a buffer's loads on its shelf, one behind the other: `itemPosition` =
  the shelf model's downstream place, `layoutMode = Line`, `separation` = the distance between its places, the buffer
  turned so that its +X is the flow. A load stays on the shelf until the shuttle takes it.
- **Called stock through the output (a station calls a tote, a decant leg pulls an empty):** `publishTo = <list>`
  publishes the storage's loads to the list while its output connection stays (do not connect the storage to the list —
  that is a push, and the build refuses both). A load a station calls (`callFrom` = the list, `callTo` its approach
  cell) or a lane pulls (`receiveFrom = List`, `pullsInTransit`) gets its caller's name in `callerLabel` (default
  `dest`; e.g. `dest = Station1In`) and leaves through the output — with `reserveExit` via its level's out-buffer and the
  lift — so route the rest of the way by it: `outputStrategy.strategyType` = `TowardDestination` (`outputStrategy.destinationLabel` = that label), or an
  Expression that compares it (`item.dest == 'Station1In' ? 1 : 0`); `item.dest` alone is a name, not an output's number, and is refused. The
  caller's place stays promised until the load arrives; a routing that sends it elsewhere keeps it promised for good.
  A load stored again loses the label. `callerLabel` must not be a label the storage reads (`laneLabels`, `ioSideLabel`,
  size or sequence labels).
- **Single-load cells (AMR floors, shelf pods):** one lane of capacity 1 per cell, each with its own `node`, and
  `deliverToLane = true`: the carrier bringing a load drives straight to the cell chosen when it sets off (place
  reserved), and a retrieved load carried out by the rack's `transportBy` team is collected in its cell.
- `simulean_model` shows the lanes as one summary (`lanes`, `lanes[*].capacity`…); `detail=full` lists each.
- **Work sequence (a crane over a ship, a block worked by a list):** `workSequence` = a data table with columns `member`,
  `kind` (`retrieve`, `store`, `relocate`, `pause`), `seq`, `id` (the load's `sequenceLabel`, default `id`), `lane`
  (store / relocate target), `time` (pause). Each member of the rack's `transportBy` team works its own steps in order:
  a retrieve goes to the Queue that **rides on that member** (`ridesOn` + `rideNodes`: the crane's platform, one node per
  bay; else the I/O node), a store's load is let in only when its step is due — feed it from a Queue with
  `offerOrder = AnyAccepted` so boxes arriving out of order pass one another —, a relocate moves a load between lanes (a
  hatch cover to its park). The crane waits in `state:STARVED_VEHICLE` (not utilisation) when its platform is full or its
  next load is not there. `dualCycle = true`: a discharge and a load per crane cycle; `lookAhead` N + `lookAheadFrom`
  (the yard storages): each member's next N loads are retrieved ahead. Results `moves`, `dual_cycles`, `hatch_moves`,
  `ship_turn` (NaN until the last step is done). Reference model `quay_work_sequence`.

## Floor staging lanes (slot lanes)

Pallets or roll cages set down on the floor in a lane and collected from its head (inbound staging behind a dock, cage
staging before loading) are a `LengthLimitedQueue` with **`slotLane = true`** and `speed` 0: the lane has a slot every
`defaultItemLength` + `gap` (slot 0 at the exit), each item takes one slot and stays where it was set — nothing moves
up. `slotAccess` says how a carrier reaches the slots: `Tail` (default) = from the tail through the empty part, an item
goes right behind the rearmost one and the head leaves first; `Side` = sideways from a walkway, an item takes the free
slot nearest the head and the oldest leaves first. `slotNodes` gives a network node per slot (lane by lane, head first;
exactly one per slot or the build fails): a team's vehicle or walker delivering there drives to its slot and collects
each item at its own slot; the lane's output `transportBy` asks one carrier per lane at a time. A lane that fills only when empty is an admission rule on the model (`content(...)` and a property set by a
reaction), not a key of the lane. Item flow statistics are those of any queue.

## Stock list, push and pull

```json
[{"op": "add", "type": "List", "name": "Stock"},
 {"op": "set", "object": "Rack", "key": "sendTo", "value": "List"},
 {"op": "set", "object": "Rack", "key": "pushToList", "value": "Stock"},
 {"op": "set", "object": "Face1", "key": "receiveFrom", "value": "List"},
 {"op": "set", "object": "Face1", "key": "pullFromList", "value": "Stock"},
 {"op": "set", "object": "Face1", "key": "pullQuery", "value": "sku == 'S1'"}]
```

A new List has no fields and no order (first pushed, first pulled). An order: `defaultOrderBy` (a field or an
expression) with `defaultDescending`; fields: `fields[i]`. A pull query is one text: conditions `field op value`
joined by `;`, then `|` and the order (`sku == 'S1'; qty > 0 | due desc`). Statistics `list:Stock.wait_avg`,
`list:Stock.content_avg`.

## Replenishment

`UnityBaseStockReplenisher` (a source of loads) connected to the rack: `skus[i]` (`sku`, `piecesPerLoad`,
`initialLoads`, `unitsPerPiece`, `useReorderPoint` + `reorderPoint`, `initialOnOrder`), `truckloadSize`, `useLeadTime` +
`leadTime` (a distribution), `unloadingWindows`, `observe`, `observePicks`, `initialStockTarget`. Statistics
`trucks_ordered`, `trucks_received`, `trucks_unloaded`, `loads_released` (loads delivered), `consumed` (loads' worth
consumed), `backlog` (loads requested, waiting to fill a truck), `lead_time_avg`, `unload_time_avg`.

- **`initialStockTarget`** is where the initial loads (`skus[i].initialLoads`) go at time 0 (default: the first element
  it is connected to). They are **placed directly**, already in their lanes at the start — not put away by the forklift,
  no transport time; a target without room gets the rest through the output, like a truck's loads (with a warning).
- **Consumption, in stock units.** A load holds `piecesPerLoad × unitsPerPiece` units (`unitsPerPiece` 0 = a piece is
  one unit; it also writes the label `units` on each piece, e.g. for a decant that adds `stock_<SKU>` from it).
  `observe` takes storages (a Storage Rack / Storage System; empty and no `observePicks` = the storages it delivers to):
  **a retrieved load** (a pull from its stock list) is a load's worth consumed — a pick face reordering a load is one.
  `observePicks` takes Picking Stations in source-container mode: **every piece picked** of a SKU in the table is one
  unit (SKUs not in the table belong to another replenisher and are ignored, so one per supplier can watch every
  station). Listing either replaces the default.
- **Policy per SKU.** Base stock (default): each load's worth consumed is ordered again. `useReorderPoint` +
  `reorderPoint` (units): whenever on hand + on order (requested loads included) falls to the point, loads are requested
  one at a time until it is above it — at time 0 too. Requests fill trucks of `truckloadSize` in request order; a
  request waits until its truck is full (as with base stock), so the reorder point must cover the time the SKUs
  together take to fill a truck, or a SKU at 0 on hand waits for the others' requests.
  `initialOnOrder`: loads already on order at the start, ordered at time 0 in trucks of `truckloadSize` (the last may be
  smaller), arriving after `leadTime` — the pipeline that delivers the first morning. The SKU table file takes the same
  columns (`reorderPoint` blank = base stock).
- **Pieces drawn on the load:** `drawPieces` (+ `piecePrefab` or `pieceSize`, `pieceRotation`, `piecesOnTop`) draws each
  load's pieces on it in layers, the next to leave on top; they travel with the load (staging, trucks) and a Line-Side
  Unpacker (one piece per pull) takes them off one by one.

## Pick faces and packing

- `UnityPickFace`: `sku`, `positions` (loads at the face), `reorderPoint`, `reorderQuantity`, `piecesPerLoad`,
  `startFull`; it pulls whole loads from the stock list and hands out single pieces through its Next Elements; the empty
  load leaves by `emptiesDestination` (a Sink or a Queue; unset = discarded at once, still counted in
  `carriers_emptied`, nothing reaches a Sink). The empty load moves with no transport and no time (model one with a
  Queue and a transport if it matters). Statistics `pieces` (pieces handed out), `loads_ordered`, `loads_received`,
  `carriers_emptied`, `stockouts`.
- **Pick face stock:** `positions` = loads held (1 open + reserve). It orders `reorderQuantity` loads (capped by the
  free positions) whenever loads held + on order ≤ `reorderPoint` (default 0: when the last is emptied; one open + one
  reserve = `positions 2, reorderPoint 1`). Without `startFull` it starts empty and orders at time 0; with it, it
  starts with `positions` loads of `piecesPerLoad`.
- Packing pieces into a carrier: a Combiner (`MultiServer`-like; `UnityCombiner`) with `inputOrder` (the main input —
  the empty carrier — first, then the pieces), `requirements` (pieces per input, after the main one: `[6]`),
  `batchMode = true` (the pieces travel inside the carrier), `delayStrategy`. The **Tote Packer** preset (Manufacturing
  pack: `simulean_types pack=Manufacturing`) is this Combiner with `requirements = [4]`, the pieces laid in the tote
  (`componentLayout = OnLoad`) and a 30-unit constant time on a bench model: place it, then set its inputs,
  `requirements` and time (and `batchMode`) as above.
- **A data-only main item (a batch header carrying a tote):** keep `visualMode = Attach` and set `drawMainItem = false`
  on the Combiner (`simulean_set object=<combiner> key=drawMainItem value=false`). The header's own look is hidden
  once it carries components and they ride on its base (the tote on the conveyor, not on a carton); its size labels,
  the lanes' lengths and every result are unchanged, and a Separator later gives the tote back drawn (the header stays
  hidden). Not `MainOnly` / `NewItem`: they destroy the components' looks.
- **Always one empty tote waiting:** the main input is a Source with `mode = InterArrival` and a very small constant
  interval (`interArrivalDistribution = 0.01`) connected straight to the Combiner: it holds its one tote while the
  Combiner is busy (BLOCKED, no backlog) and makes the next as soon as it is taken. Its `output` counts the totes used.

## Goods-to-person picking (shelf pods, source totes)

A Picking Station with `sourceContainers = true`: its stock input (`stockSources`) receives the containers (pods) a
robot brings; each carries its stock as numeric labels `stock_<SKU>` (`stockLabelPrefix`) and its presented face as
`face` (`faceLabel`, 1..`faces`). The order container's pick list (`pick_<SKU>` labels, a table…) gives the lines; a
line's face is the order's label `face_<SKU>` (`faceLabelPrefix`), else the pod's. Per line: turn (`faceTurnBaseTime` +
`faceTurnTime` per step between adjacent faces) when the face differs, then `lineTime`; the pieces go into the order
container, the pod's label drops. In the 3D view (fleet `loadKeepsHeading`) the pod turns on its robot during that
turn only, ending with the asked face towards the operator (face 1 = the pod's front; the station's staff position
gives the direction); elsewhere it keeps the heading it was lifted with — give the pods' starting headings by turning
the storage's cell anchors (`laneHeading`, on in the preset), not by their `face` label, which is the face the model
counts as presented. `stockCapacity` = pods presented at once. The stock input and the returns port stand
at the station's `location`: robots deliver into the stock input (the feeding element's `transportBy`) and the station's
own `transportBy` carries the returns — set `transportOrders = false` so it does not also carry the order containers.
With `transportBy.release = WhenItemLeaves` on the storage and the approach cells, the pod's robot stays under it from
its cell to the bay (HELD while picking) and takes it back: one request per visit. **Calling the pods:** `callAhead = n`
with `callFrom` (the storage's stock list), `callTo` (the first approach cell, which pulls from that list and then takes
only what is called) and `waitingOrders` (the order queue in front): the station calls, for the first line no pod present or
called holds, the pod with that SKU the storage scores best from `callTo` (`retrievalScore = -lane.distance`: the nearest),
ties by the other waiting lines it serves; at most n called and not yet at the bay — on their way, waiting before
`callTo` and in the approach cells: a call needs no free place at `callTo`, so n is the station's pipeline (the cells'
places plus the robots waiting before the first cell, on their own nodes). `callOrdersAhead` (default 1) is how many
waiting orders are called ahead after the current one; more calls pods that reach the bay out of turn and go back unused. The pod leaves through `returnsDestinations`
once no line of the current order — or of the next one, already queued in front of the station — needs it (pile-on);
a pod that served nothing waits for an order that needs it, unless the stock input is full while a line waits. By
default the station holds one order at a time: queue the orders in front of it. **A put wall:** `openOrders = n` (> 1)
holds n orders open at once, each in its own container: every line of any open order the pod at the bay holds is picked
before the pod goes back (lines per presentation rise, the station keeps working while pods travel), the next line by
`openOrderRule` (`OldestOrder`, default, or `NearestCompletion`), and each order leaves when its last line is picked.
Calls cover the lines of all open orders, then `callOrdersAhead` waiting ones. Only with `sourceContainers` (the build
refuses it otherwise). **Orders on named cells:** `cellLabel = side` puts each order on the cell its label names
(0..`openOrders`-1: a goods-to-person station with PUT A / PUT B reads `side` = 0 / 1); an order whose cell is taken
waits although another cell is free; route the output by the same label (`outputStrategy` Expression `item.side`). A
swap `Delay` in front of each cell with `reserveExit = true` starts only once its cell is free, and the source an order
on its way to a reserved place needs stays at the station meanwhile. **Batch totes as sources:** `subItemStock = true`
counts a source's sub-items of type X as its stock of X besides its `stock_X` label (a put wall or bench fed with the
batch totes a goods-to-person station filled); a line moves those pieces into the order first. **The picker's work:**
`lineResources = true` with `processBy.team` = the picker's team makes each line (turn and pick) take a member — held
for the line, released after it — besides the order's own process; a picker who stands at the station starts at once
(same throughput) and reads the station's processing share as utilisation. Off, the lines take nobody and a picker team
reads only the orders' closes. **The view** of a model
with a `SourceSocket` (a conveyor front row) draws the source picked from there and the next on `PreSource`; the open
orders on `StockSocket_<cell>`. **Complete orders waiting downstream:** `holdCellUntil = <queue>` (several open orders)
keeps a complete order's cell — counted in `openOrders`, the order drawn on it — until the order leaves that queue (the
hidden queue the orders wait in for a packer, its `transportBy` the packers); no new order takes the cell meanwhile. The
view option `cellLights` switches the model's `PutLight_k` (the cell a line is being picked into) and `CompleteLight_k`
(a complete order waiting) — the `PutWall` and `G2PStation` models carry them. The station's `content_avg` is then the open orders on average and its `stay_avg` the order
cycle time at the station. Pods back into a storage with `deliverToLane` go
straight to a free cell chosen by its `placementScore`. The station's own results in this mode: `picks`, `pick_lines`,
`source_containers` (presentations), `lines_per_presentation` (`pick_lines / source_containers`), `face_turns`; the storage's:
`putaways`, `retrievals`, `relocations`, `occupancy`.

**Decanting into source totes:** a Combiner with the empty tote as its main input and the case as its component
(`requirements = [1]`) and `stockFromComponents = true` adds the case's `units` to the tote's `stock_<sku>` when its
process ends (`stockSkuLabel` / `stockUnitsLabel` / `stockLabelPrefix` name the labels; a case without `sku` counts as
its type, without `units` as 1); the full tote then goes to the storage or straight to a station's stock input.

## Goods-to-person with mobile robots (recipe)

Shelf-lifting robots bring whole pods from single-pod cells to a picking bay and take them back. The Intralogistics
pack has a preset per piece (`simulean_types pack=Intralogistics` lists them with what they place); each is an existing
element with its settings, so `simulean_types type=…` gives its fields and every key stays a study parameter.

| Preset (`simulean_add_element type=…`) | Places | Keys it sets |
|---|---|---|
| `Robot Charger` | a Transport Node with the `RobotCharger` model (0.45 × 0.60 × 0.30 m) 0.76 m behind it, so its `DockSocket` (where the robot's centre stops) is on the node and its `Lamp` lights while a robot charges | — |
| `Pod Storage Field` | a Storage System of 2 × 6 cells at a 1.5 m pitch: one lane of capacity 1 per cell, each on its own node (`PF1_R0C0`…, unique per scene) | `deliverToLane = true`, `locationPolicy = Score`, `placementScore` / `retrievalScore` = `-lane.distance` (the nearest cell along the network), `scorePulls = true` (a call takes the pod nearest the station), `transportBy.release = WhenItemLeaves` (the robot stays under its pod), `putAwayByTransport = false`, `laneHeading = true` (a pod stands with its cell's heading until lifted) |
| `Pod Approach Cell` | a Queue of one pod in front of a bay | `capacity = 1`, `transportBy.release = WhenItemLeaves` |
| `Shelf Pods` | a Source of 24 pods (the `ShelfPod` model, 1.20 × 2.20 × 1.20 m, `CarrySocket` 0.42 m) at time 0, from its own inline table | `createLabels`: `stock_A` … `stock_D = 20`, `face = 1` |
| `Pod Picking Station` | a Picking Station on the `PickingStation` model | `sourceContainers = true`, `faces = 4`, `faceTurnBaseTime` 1 s + `faceTurnTime` 1 s per quarter, `lineTime` 9 s, `delayStrategy` 6 s, `stockCapacity = 1`, `transportOrders = false`, `callAhead = 4` (wire `callFrom`, `callTo`, `waitingOrders`: the build refuses a call without them), `openOrders = 8` (a put wall of order totes on the model's bins), `transportBy.release = AtDelivery` (the pod back in a cell frees its robot) |
| `Pod Replenishment Station` | a Multi-Server on the `UnpackingStation` model | `capacity = 1`, 60 s, `exitLabels`: `stock_<SKU> = 20` and `replenished` |
| `Mobile Robot Fleet` | a Resource Team of AGVs | `travel = Network`, `traffic = true`, `trafficDeadlocks = Avoid`, `speed` 1.5 / `speedLoaded` 1.2 m/s, `turnTime` 1.5 s, `members[0].loadTime` / `unloadTime` 4 s, `energy.*` (100 = full; 30 / h busy, 6 / h idle, 300 / h charging; `chargeBelow 0.25`, `chargeTo 0.85`, `opportunityBelow 0.6`, `releaseAbove 0.35`), `parkWhenIdle`, `loadKeepsHeading`, `showBatteries` |

Times are seconds converted to the clock's unit when placed; `simulean_add_team kind="mobile robot"` gives the AGV look
and 1.0 m/s only (a kind is a look, not these settings).

1. **The floor first:** the network with its one-way aisles (`Transport Network`, its nodes, `connect`), and
   `nodeCapacity = 1` on it — `trafficDeadlocks = Avoid` works only on reserved nodes and one-way aisles, two-way
   only into dead ends (`simulean_validate` warns).
2. **Cells and chargers on the network:** place the field and the chargers **under it**
   (`simulean_add_element type="Pod Storage Field" parent=Net`, `type="Robot Charger" parent=Net`): a node is part of
   the network only as its child. Connect each cell node to its aisle (`connect from=PF1_R0C0 to=…`) and each
   charger's node to the service lane.
3. **The fleet:** `simulean_add_element type="Mobile Robot Fleet"`, its members, `network`, `parkingNodes`
   (`parkWhenIdle` needs them) and `energy.chargers` = the chargers' nodes (empty = a robot charges where it stands).
   `transportBy.team` = the fleet on the field and on every element a pod is carried from.
4. **Pods:** `Shelf Pods` connected to the field (its pods go into their cells at time 0, no trip); the field's
   `ioNodes` / `location` are the bays' nodes, so `lane.distance` measures from where a pod returns. The SKUs of the
   pod labels, the orders' pick list (`pick_<SKU>`) and the replenishment's `exitLabels` must name the same SKUs.
5. **The bay — the loop the station drives:**
   - The field pushes its pods to a List (`sendTo = List`, `pushToList = Stock`); `transportBy.team` = the fleet on the
     field, on each approach cell and on the station.
   - Two or more `Pod Approach Cell`s on their nodes in front of the bay (`location`), chained (`nextElements`); the
     first pulls from the list (`receiveFrom = List`, `pullFromList = Stock`), the last is the station's
     `stockSources`.
   - The orders wait in a Queue in front of the station (its main input); the station's `nextElements` take the order
     totes away on a plain link (`transportOrders = false`), `returnsDestinations` = the field.
   - The call: `callFrom = Stock`, `callTo` = the first approach cell, `waitingOrders` = the orders' queue, `callAhead`
     = the pods on their way and in the cells at most (the preset's 4 with two cells).
   - The robot under its pod: `WhenItemLeaves` on the field and the cells (the presets set it), `AtDelivery` on the
     station, where the pod goes back to a cell ([resources.md](resources.md) *A carrier that stays with its load*).
     One request per pod visit: the fleet's `served` equals the station's `source_containers`.
   - A pod whose `stock_<SKU>` runs low is routed to the replenishment station (an expression on the label), then back
     to the field.
   - Feed the bay: each visit keeps a robot from its cell to the bay and back. Robots needed ≈ visits per hour ×
     (travel out + approach wait + bay time + travel back) / 3600; short of that the bay waits for pods.
6. **Views (optional):** `Network Floor Markings` (node stickers, one-way chevrons) and `Congestion Heat Map` (tracks
   by occupancy in a run), both `simulean_add_element type=…`.

**Checks:** `simulean_validate` clean (nodes, chargers, parking); a short `simulean_run_headless` then the station's
`picks`, `pick_lines` and `source_containers` (lines per presentation), the storage's `occupancy`, the fleet's
`utilization`, `charging_avg` (against the number of chargers), `charge_min` and `traffic.deadlocks_resolved` and
`traffic.uncertified_entries` (0 and 0 is the aim: Avoid forces a deadlock only after an entry it could not certify). Allocation: compare `assignment` = `TaskFirst`
against `Batch` with a `batchPeriod` on `distance_empty` per `tasks` ([resources.md](resources.md)).

## Sorter loop (cross-belt sorter)

In a model file (the runner, a study) it is one element, type `CrossBeltSorter`, given by its size: `straightLength`,
`curveRadius`, `carrierPitch`, `speed`, `inductionPosition`, the chutes (`chutesPerStraight`, `firstChute`,
`chuteSpacing`, or `chutePositions`), `chuteLength`, `chuteSpeed`, `maxRounds`; each is a study factor
(`Sorter.speed`). An item goes to the chute of its `route` (1, 2… unless `chuteRoutes` says otherwise); `nodest` = 1
(whatever its `route`) or `maxRounds` rounds, to the reject chute. Connect the induction to it, and each way out as a `PortOutput` with `port` the
chute's number (or name) or `reject`. A chute holds the items that fit in its length (`length` label).
**No chute** (`chuteLength` = 0; `chuteLengths[k]` for one of them; `rejectLength`): the items go from the carrier straight into
the next element — a conveyor, a Stacker — and go round again when it cannot take them; never a Delay in between; a Queue before a station with
`processBy.acquireBeforeEntry`. A condition of such an outlet reads the item, not `element.` / `origin.`.
Its next element needs a name of its own. It is destination routing (`TowardDestination`, the label `sorterOutlet` written by the sorter); items that already carry a
destination name: `routeLabel=dest` and those names in `chuteRoutes`. Into a lane with carriers of its own (`entryPitch`,
another sorter) an item gets on only when one comes by just then: put a belt between. With nothing
connected they go round until `maxRounds`. A baggage carousel: no chutes, a high `maxRounds`. Results name its
parts: `Sorter_Chute07.input`, `Sorter_Reject.input`, `Sorter_Ring00.input` (the induction); a reaction listens to the element before or after it, not to the sorter. Stop it with a Timetable or a Shift.

In a scene it is one element too, *Cross-Belt Sorter Loop* (the **Cross-Belt Sorter** preset places it with its infeed
belt), with the same settings; its deck, carriers and chutes are drawn from them, so change a size with `simulean_set`
and the look follows. `carrier` = `CrossBelt`, `TiltTray` (a tray tips at its item's outlet) or `Plate` (a carousel): look
only. **Its position is the start of its first straight, not its centre:** from there the straight runs along its +X, and the
loop lies on its left, up to `2 × curveRadius` in +Z; positions along it (`inductionPosition`, `chutePositions`)
count from that point. A loop around (145, 32) with straights of 64 m and a radius of 4 stands at (113, 28).
Connect the infeed to it (`simulean_connect`) and end it at the induction. Its Next Elements are its chutes' in order: the first
element connected takes chute 1, the next one chute 2…; for one chute set `nextElements[4]` (chute 5; the same element may
take several, an empty one leaves its chute with nowhere to go), and `rejectTo` for the reject chute. A click on a chute in
Play opens that chute. Nobody walks to a sorter or carries from it: put a Queue or a Stacker after the chute and let the
team take the items there.

Under it is a loop of **Conveyors (Length-Limited Lanes) with carriers**, cut at the induction (position 0) and at each
chute; build one by hand only for what the element does not have (a ring with another station on it). Every lane:
`speed`, `entryPitch`, `entryPhase` = the first lane's + its start ÷ speed, `gap` 0, Next Elements = the chute(s) at its end
first, then the next lane (`FirstAvailable`). The induction lane: `inputStrategy.priority` = the last lane (the ring first:
the induction takes only free carriers) and `entryLabels` `rounds = (item.rounds ?? 0) + 1`. Chutes admit
`item.route == k && (item.nodest ?? 0) != 1`, the reject chute (last point before the induction) `(item.rounds ?? 0) >= 3 || (item.nodest ?? 0) == 1`. An
item whose chute is full goes round again. Check: `rounds` on what leaves (recirculation), the reject chute's `input`.

**A conveyor lane that turns a corner, climbs or curves** is one lane whose own bed (`UnityRollerConveyor`, the
lane's `Rollers` child) is shaped: `segments` in flow order, each a `Straight` (length), an `Arc` (radius, angle, right
or left) or an `Incline` (horizontal length, rise). The lane's length is the bed's centre line (kept in step when the
bed is rebuilt), its items ride along it facing the flow, and its joints are the bed's two ends. Lay a shaped lane with
`route=` (below) or set `segments` on its bed.

## Laying conveyors (corners, junctions, the joint check)

**A connection is not a belt.** Items cross it in no time, so two conveyors joined in the flow but apart on the floor lose
the time of the way between them and are drawn jumping. Lay every stretch the plan has, each end on the next one's start,
at the same height (a climb or a drop is an incline piece of the bed), and finish the line when the check below reports
nothing. A plan's lengths stay: the way through a joint keeps its length, since what a corner or side Transfer takes from the
lanes it carries at their speed (the answer's `path` says so, or by how much it changes).

Lay conveyor lines with the commands, never by moving pieces by hand: `simulean_connect` joins two conveyors where they
meet, trims the lanes so that each lane's length is its drawn centre line, and adds a **Transfer** (one element: a
junction module, several inputs and outputs, one item at a time) where one is needed. Conveyors are a Conveyor lane
drawn by its own bed (straight or shaped) and Transfers; anything else is not joined or checked.
- `simulean_connect from=A to=B`, `piece=auto` (the default): in line, a gap or overlap up to 3 m is closed by A's exit
  and a side offset up to 0.1 m by moving B, whole, onto A's line; a **heading change** end to end (any angle) puts a
  corner Transfer where the centre lines meet, both lanes trimmed to its ports (`piece=curve`: an arc at the start of B
  instead, no element); **A ending on B's side** splits B there around a side Transfer, a merge (B keeps its name
  upstream, the downstream part is `B 2` with its settings and connections; the run is the first input); **B starting
  on A's side** splits A around a side Transfer, a divert — route it by the Transfer's `outputStrategy` (output 0 on
  along the run, output 1 the side lane; the answer says so). A lane to or from a Transfer gets a port on a free side of
  it (`from=Lane to=<Transfer>`; a side already taken is refused, and a lane at a small angle to the run — under the arctangent of
  `moduleWidth ÷ moduleLength`, 45° on a square module — takes the end, not the side). Widths come from the lanes (a narrower side lane is
  fine). Everything is planned before anything changes: a joint that would leave a lane under 0.3 m, a height step, a
  shaped lane to split or an arc to trim refuses the connect, nothing changed (`piece=none` only connects). Connecting
  again lays nothing more. `piece=curve` / `piece=transfer` between elements that are not two such conveyors is
  refused, nothing changed.
- **A lane's width** — `laneWidth=<m>` on `simulean_connect` sets the beds of the lanes the joint joins before it is
  laid, in the same undo step (0.56 tote, 0.76 carton).
- **A whole lane with its corners** — `simulean_add_element type=Conveyor route="x,z;x,z;…" laneWidth=0.76` lays one
  lane over the points (flow from the first, roller top 0.85 m): its bed a straight per leg and an arc at each point
  that turns, any angle up to 170°, of the joiner's radius for the width (`max(0.8, 1.8 × width)` m); the lane's exit at
  the last point. Refused, nothing placed, for a sharper turn (a U-turn is two corners: add a point) or a leg shorter
  than the arcs at its ends need.
- **The check** — `simulean_model section=conveyors` (optionally `objects=` / `problems=true`) lists each conveyor (its
  ends, headings, width, model and drawn length, its bed's shape or a Transfer's ports) and every bad joint along the
  flow connections: a missing corner, an angled joint, a gap, an overlap, a side offset, a height step, a width change,
  an end landing on another conveyor's side, a lane that does not meet its Transfer port, conveyors running through
  each other, a lane longer in the model than drawn, a **jump** (connected ends over 3 m apart that no team bridges with
  `transportBy`, or a conveyor over 1 m from the sorter's outlet or infeed point it is connected to; the text gives the
  point) (end faces more than 1 cm apart or headings more than 2° apart is a
  bad joint) — each with its fix (usually a `simulean_connect`). A fix is proposed only when that connect, tried
  without changing anything, lays something: apply the fixes one by one, re-reading the check, until
  it reports none. A machine that moves its items along its model (*Baggage Screening Machine*) is checked where a belt meets it; the summary names the
  connections with anything else (a server, a sink) as not checked: look at those yourself. `simulean_validate` repeats them as `conveyors:` warnings; a laid-out line has none.

## Fulfilment centre presets

The Intralogistics pack's presets for a tote-based fulfilment centre. Each places a group of existing elements wired
inside it (so `simulean_types type=…` gives each element's fields and every key stays a study parameter); what joins
the groups — the tote loop, the orders, the stock list a station calls from — is yours. Flow along the group's +X,
front on −Z; times in seconds and speeds in m/s, converted to the clock's unit when placed; names unique per scene
(routing expressions read them; they follow when the preset is placed with `name=` or its group renamed, and one part renamed alone
leaves the values that name it, `item.dest == '…'`, to correct: `warnings` says where). The group is moved, renamed, removed and repeated by its name.

| Preset (`simulean_add_element type=…`) | Places | Wire |
|---|---|---|
| `Shuttle AS-RS Aisle` | a Storage System of 2 × 80 double-deep (`capacity` 2, `Lifo`) positions × 12 levels (lanes `AL01P01`…), a shuttle per level (one team on `Axes`, 3 m/s, members `level = k`, requirement `level == lane.level`), an in- and an out-buffer of 2 per level (`ioNodes` by `level`, `inboundPerIoNode`), in- and out-lifts (teams of one with two places, `rounds`, `oneDrop`), the in- and out-spur; stored totes published to `<name> Stock` (`publishTo`, `reserveExit`) | feed the in-spur (a tote without `level` gets one in rotation); connect the out-spur on and route by `item.dest` |
| `Tote Spur Module` | lane in (1 m/s) → pop-up divert (through / side transfers, one tote each) → spur in (0.6 m/s); spur out → pop-up merge (the lane first) → lane out | totes with `dest` = the spur in's name go down it while it has room |
| `Tote Picking Station` | a Picking Station (`sourceContainers`, `cellLabel = side`, 2 open orders, lines 6-7-8 s) with a leg in / swap (1.7 s, `reserveExit`) / leg out for the source and for batch places A and B | batches labelled `side` 0 / 1; to call totes set `callAhead`, `callFrom` (the aisle's stock list), `callTo`, `waitingOrders` |
| `Put Wall + Packing Benches` | a Picking Station on the put wall (`subItemStock`, 70 open orders, lines 5–6 s, `cellLights`, `holdCellUntil` = Done), the batch leg / swap / leg out, the orders' queue, Done → two packers → Pack (Multi-Server of 2, 40-48-60 s) → push-off | orders into `<name> Orders`, batch totes into `Batch In`, the push-off on to the carton line |
| `Single Bench` | a Picking Station of one order (4 s a line + 24 s) on the single bench, its leg / swap / leg out, the orders' queue, the bag carried by the bench's operator to the outfeed | orders into `<name> Orders`, batches into `Batch In` |
| `Decant Station` | a Combiner (empty tote + one case, `stockFromComponents`, 40–60 s, `MainOnly`), the tote leg / swap / leg out, a Line-Side Unpacker on the pallet lift table (case per pull, the decanter carries it), the empty-pallet stack | pallets of cases (`sku`, `units`) into `Pallet Place`, empty totes into `Tote In` |
| `Cross-Belt Sorter` | see *Sorter loop* above | parcels with `route` 1–22 into the infeed; the sorter's Next Elements in chute order, `rejectTo` |
| `Dispatch Dock` | a Stacker of a roll cage per route (`ByKey` on `route`, 48 a cage) released by an `AtTimes` reaction at the cut-offs (13:45, 17:45, 21:15), 2 slot lanes of 7 cages (`Side`), 2 cage pushers, the trailer (a gated Queue on its deck) released to `Departed` at 14:00, 18:00, 21:30 | the sorter's chutes into the cages |
| `Fulfilment Waves` | three schedule Sources (batches, multi-line and single-line orders) with inline tables of hourly waves 07–19 h (`pick_<SKU>`, `route`, `cutoff`, `side` / `wall` / `bench`), each into its waiting queue | each waiting queue on to its stations |

**Checks:** the aisle's `occupancy` and its shuttles' `utilization`, the lifts' trips, the stations' `pick_lines` per
`source_containers`, the sorter's reject chute `input` and `rounds`, the trailer's input before each departure.

**Many stored totes in the 3D view:** `simulean_set` `instanceStoredLoads = true` on a storage draws the loads resting
in its lanes GPU-instanced (a few draws instead of one renderer per tote; same look; a moving tote draws itself). View
only, not a study parameter; off by default.

**Where held loads are drawn (view only, defaults unchanged):**
- *Double-deep lanes of a grid:* `laneGrids[i].placeOffsets` = one offset per place from the lane's position, in the
  grid's frame (place 1 = the load stored first, a Lifo lane's rear): e.g. `(-0.31,0,0),(0.31,0,0)` on the aisle's −X
  side, `(0.31,0,0),(-0.31,0,0)` on its +X side, with `itemStackSeparation = 0`.
- *A shuttle reaching from the aisle:* `reachFromTrack = true` on its team keeps each member's body on the line through
  its home node (put the home nodes on the aisle axis) while the tote and the model's arms reach across to the lane.
- *Cage / pallet stacks:* on a Stacker, `stackLayout = Layers` with `layerSize` (the carrier's inner floor, in the
  items' x / z) or `layerColumns` × `layerRows` fills layers side by side; `stackCarrier` (a model, e.g. `RollCage`)
  is put under the released stack, its `LoadSocket` at `stackBaseHeight`, and travels with it.
- *Benches with many open orders:* on a Picking Station, `openOrderView = Hidden` draws only the order being picked
  into; `SocketsOnly` draws the open orders on the model's `StockSocket_k` and hides the rest (`Row`, the default, puts
  the cells past the sockets in a row above the station). `StockSocket_k` children of the station count as its sockets:
  delete those you added for the cells when the waiting orders should not be drawn.

## Milk run (tugger train)

`simulean_add_element type="Tugger Train" name=Train` (component `UnityMilkRun`) **places no team**: add one and name it.

```json
[{"op": "add_team", "name": "Tuggers", "members": 1, "kind": "tugger"},
 {"op": "set", "object": "Train", "key": "transportBy.team", "value": "Tuggers"},
 {"op": "set", "object": "Train", "key": "capacity", "value": 4},
 {"op": "set", "object": "Train", "key": "stops[0].name", "value": "Stop1"},
 {"op": "set", "object": "Train", "key": "stops[0].emptiesOrigins", "value": "EmptyBin1,EmptyBin2"},
 {"op": "set", "object": "Train", "key": "emptiesDestination", "value": "EmptyReturn"},
 {"op": "set", "object": "Train", "key": "flows[0].name", "value": "Flow1"},
 {"op": "set", "object": "Train", "key": "flows[0].origin", "value": "KitBuffer1"},
 {"op": "set", "object": "Train", "key": "flows[0].stop", "value": "Stop1"},
 {"op": "set", "object": "Train", "key": "flows[0].destination", "value": "LineFeed1"},
 {"op": "set", "object": "Train", "key": "flows[0].maxPerTour", "value": 2},
 {"op": "set", "object": "Train", "key": "legs[0].from", "value": "Depot"},
 {"op": "set", "object": "Train", "key": "legs[0].to", "value": "Stop1"},
 {"op": "set", "object": "Train", "key": "legs[0].time", "value": "60"}]
```

- **`trains`** is how many trains run at once; each is driven by one member of `transportBy.team` (the team needs at
  least that many members).
- **Load / unload times, first found wins:** a flow's own `flows[i].loadTime` / `unloadTime` (with
  `flows[i].overrideTimes`; setting a time turns it on) for its carriers; then the train's `transportBy.loadTime` /
  `unloadTime` (with `transportBy.overrideLoadTimes`); then each member's own (0 by default). Empties:
  `emptiesLoadTime` / `emptiesUnloadTime` (with `overrideEmptiesTimes`), then the same fallbacks. More:
  [resources.md](resources.md) *Load and unload times*.
- **Tours:** `flows[i]` (`name`, `origin`, `stop`, `destination`, `maxPerTour`, `minPerTour`, `optional`, `filter`,
  `overrideTimes`, `loadTime`, `unloadTime`);
  `stops[i]` (`name`, `node`, `emptiesOrigins`, `emptiesDestination`, `emptiesFilter`); `tourTypes[i]` (`name`,
  `flows`, `stops`; none = one tour of everything) and `pattern` (their order). The depot is `depotName` (`Depot`).
- **Legs:** `legs[i]` (`from`, `to`, `time` — a distribution); `symmetricLegs = true` uses each leg both ways. **A leg's
  time replaces the travel model for that hop** — whatever the team's `travel`, nothing is added on top. A hop without a
  leg: a spatial team (`Straight`, `Network`…) drives it by its travel model to the stop's location (`stops[i].node`,
  `depotNode`); an `Abstract` team takes `transportBy.travelTime`, else no time. **Travel mode for a train given by its legs:**
  `travel = Abstract` on its team (the times are exactly the legs). With a spatial team, a member not at the depot first
  drives there by its travel model before its first tour (once): set its `homeNode` to the depot's node, or use Abstract.
- **Departure:** `departure` = `Ready` (the default), `Schedule` (`departureInterval`, `firstDeparture` or a
  `timetable`), `ScheduleWhenReady`, `ReadyOrSchedule`; `readyRule` = `Any` or `All`.
  - **`Ready`:** a train waiting at the depot leaves as soon as its next tour is ready. With `readyRule = Any` (the
    default) that is one (non-optional) flow ready; with `All`, every flow. A flow is ready when its origin offers
    max(1, `minPerTour`) carriers not claimed by another train **and** its destination has room for them: with the default
    `minPerTour`, one carrier waiting is enough. Several trains each check this on their own.
  - `readyMaxWait` (> 0): a train that has waited that long leaves as soon as any flow of the tour is ready.
    The wait counts from its arrival at the depot. With nothing left to carry it does not lengthen the run.
    A load that its flow's filter takes only later than that stays at its origin: the run tells what was left undelivered.
- **On demand, with no fixed tour** (a shuttle or a lift that goes where something waits): not a Milk Run but a team with `capacity` and
  `rounds` ([resources.md](resources.md) *Several loads per trip*).
- **Empties — the one pattern:** an element that empties carriers (a Line-Side Unpacker, a Separator) sends them through
  its `emptiesDestination` to a **Queue at the stop**; that Queue is listed in `stops[i].emptiesOrigins`; the train
  brings them to `emptiesDestination` of the milk run. Listing the unpacker itself, or any element with its own Next
  Elements, is a build error (the train would take over its output).
- Statistics: the team (`team:Tuggers.utilization`; a train waiting for its departure is `state:WAITING_DEPARTURE`,
  not busy); the milk run's own `tours`, `tour_time_avg`, `delivered` (per flow `delivered:Flow1`), `empties_returned`,
  `departure_wait_avg`, `stage_outbound_avg`.

## Line side

`UnityLineSideUnpacker`: `capacity` (carriers at once), `unpackOrder`, `copyCarrierLabels`, `emptiesUseCapacity` (an
empty carrier keeps its place until collected), `emptiesDestination` (the Queue at the train's stop), `usePieceTime` +
`pieceTime`, `useChangeTime` + `changeTime`, `changeTimeFirst`; its Next Elements get the pieces one by one (e.g. a
Combiner's component input). **`changeTime` is per carrier**: it runs before the first piece of each new carrier (state
`SETUP`); by default not before the run's first carrier (the line starts with it in place). **`pieceTime` is per
piece**: each piece takes it before it can leave. Neither set = the pieces are handed over at once. **A fixed handling
time for every carrier, the first included:** `changeTimeFirst = true` — `changeTime` then runs before the first carrier
too (12 pieces in 3 wagons, `pieceTime` 1, `changeTime` 2: the last piece leaves at 16 by default, at 18 with it).
A Separator with `mode = Unpack` and `processTime` takes that time once per carrier, then releases all its pieces together; its empty carrier frees its
place as soon as it has gone to the `empties` port (it waits there outside the capacity) — as the unpacker with
`emptiesUseCapacity = false`; there is no switch. The unpacker's content counts carriers and pieces together;
`simulean_diagnose` shows `carriers` (against `capacity`) and `pieces` apart. Its `input` / `output` count carriers and
pieces together (output = pieces + empty carriers): pieces delivered = the next element's `input`; carriers =
`carriers_emptied`. Statistics `pieces_avg`, `pieces_min`, `pieces_max`, `carriers_emptied`.
