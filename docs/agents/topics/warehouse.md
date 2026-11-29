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
- **Several I/O points:** `ioNodes[i]` (`node`, `side`); a load whose text label `side` (`ioSideLabel`) matches a point's
  side comes in and goes out there, else the first point; none = the rack's `location`.
- **Single-load cells (AMR floors, shelf pods):** one lane of capacity 1 per cell, each with its own `node`, and
  `deliverToLane = true`: the carrier bringing a load drives straight to the cell chosen when it sets off (place
  reserved), and a retrieved load carried out by the rack's `transportBy` team is collected in its cell.
- `simulean_model` shows the lanes as one summary (`lanes`, `lanes[*].capacity`…); `detail=full` lists each.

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
`initialLoads`), `truckloadSize`, `useLeadTime` + `leadTime` (a distribution), `unloadingWindows`, `observe`,
`initialStockTarget`. Statistics `trucks_ordered`, `trucks_received`, `trucks_unloaded`, `loads_released` (loads
delivered), `consumed` (loads retrieved from the observed storages), `backlog` (consumed loads not yet reordered),
`lead_time_avg`, `unload_time_avg`.

- **`initialStockTarget`** is where the initial loads (`skus[i].initialLoads`) go at time 0 (default: the first element
  it is connected to). They are **placed directly**, already in their lanes at the start — not put away by the forklift,
  no transport time; a target without room gets the rest through the output, like a truck's loads (with a warning).
- **`observe` takes storages only** (a Storage Rack / Storage System; empty = the storages it delivers to) — not a pick
  face or a queue. **Consumption counts when a load is retrieved** from an observed storage (a pull from its stock list),
  not when its pieces are used: a pick face reordering a load is one consumed load.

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
waiting orders are called ahead after the current one; more calls pods that reach the bay out of turn and go back unused. The pod leaves through `returnsDestination`
once no line of the current order — or of the next one, already queued in front of the station — needs it (pile-on);
a pod that served nothing waits for an order that needs it, unless the stock input is full while a line waits. By
default the station holds one order at a time: queue the orders in front of it. **A put wall:** `openOrders = n` (> 1)
holds n orders open at once, each in its own container: every line of any open order the pod at the bay holds is picked
before the pod goes back (lines per presentation rise, the station keeps working while pods travel), the next line by
`openOrderRule` (`OldestOrder`, default, or `NearestCompletion`), and each order leaves when its last line is picked.
Calls cover the lines of all open orders, then `callOrdersAhead` waiting ones. Only with `sourceContainers` (the build
refuses it otherwise). The station's `content_avg` is then the open orders on average and its `stay_avg` the order
cycle time at the station. Pods back into a storage with `deliverToLane` go
straight to a free cell chosen by its `placementScore`. The station's own results in this mode: `picks`, `pick_lines`,
`source_containers` (presentations), `lines_per_presentation` (`pick_lines / source_containers`), `face_turns`; the storage's:
`putaways`, `retrievals`, `relocations`, `occupancy`.

## Goods-to-person with mobile robots (recipe)

Shelf-lifting robots bring whole pods from single-pod cells to a picking bay and take them back. The Warehousing
pack has a preset per piece (`simulean_types pack=Warehousing` lists them with what they place); each is an existing
element with its settings, so `simulean_types type=…` gives its fields and every key stays a study parameter.

| Preset (`simulean_add_element type=…`) | Places | Keys it sets |
|---|---|---|
| `Robot Charger` | a Transport Node with the `RobotCharger` model (0.45 × 0.60 × 0.30 m) 0.76 m behind it, so its `DockSocket` (where the robot's centre stops) is on the node and its `Lamp` lights while a robot charges | — |
| `Pod Storage Field` | a Storage System of 2 × 6 cells at a 1.5 m pitch: one lane of capacity 1 per cell, each on its own node (`PF1_R0C0`…, unique per scene) | `deliverToLane = true`, `locationPolicy = Score`, `placementScore` / `retrievalScore` = `-lane.distance` (the nearest cell along the network), `scorePulls = true` (a call takes the pod nearest the station), `transportBy.release = WhenItemLeaves` (the robot stays under its pod), `putAwayByTransport = false`, `laneHeading = true` (a pod stands with its cell's heading until lifted) |
| `Pod Approach Cell` | a Queue of one pod in front of a bay | `capacity = 1`, `transportBy.release = WhenItemLeaves` |
| `Shelf Pods` | a Source of 24 pods (the `ShelfPod` model, 1.20 × 2.20 × 1.20 m, `CarrySocket` 0.42 m) at time 0, from its own inline table | `createLabels`: `stock_A` … `stock_D = 20`, `face = 1` |
| `Goods-to-Person Picking Station` | a Picking Station on the `PickingStation` model | `sourceContainers = true`, `faces = 4`, `faceTurnBaseTime` 1 s + `faceTurnTime` 1 s per quarter, `lineTime` 9 s, `delayStrategy` 6 s, `stockCapacity = 1`, `transportOrders = false`, `callAhead = 4` (wire `callFrom`, `callTo`, `waitingOrders`: the build refuses a call without them), `openOrders = 8` (a put wall of order totes on the model's bins), `transportBy.release = AtDelivery` (the pod back in a cell frees its robot) |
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
     totes away on a plain link (`transportOrders = false`), `returnsDestination` = the field.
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
  - `readyMaxWait` (> 0): a train that has waited that long leaves as soon as any flow of the tour is ready. `fillTimeout`
    is for `Dynamic` tours only.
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
