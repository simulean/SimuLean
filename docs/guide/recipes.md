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

**Customers who give up after waiting**: on the Queue, *Max wait* (a time, or `uniform(5, 10)` for a patience of each one), *On timeout* = *Reroute* and, as *Timeout target*, a Sink "Given up". Lost demand = its `input`, or `timeouts` of the
queue ([the rules](../../Assets/Docs/Resource_Primitives.md#4-a-limit-on-any-wait-max-wait)).

**Peaks during the day** (a shop, an emergency department): a Source in the mode *Rate Table*, with a period for each stretch: its start and its rate, in arrivals per time unit. In minutes from 8:00: `0 → 0.2`, `120 → 0.6`, `240 → 0.3`, `600 → 0`. The
last rate holds to the end, so finish with 0 to close the door.

**Arrivals from a table** (orders, a production plan, appointments): `simulean_load_table object=Src file=orders.csv`; by hand, [your data from Excel](results-and-data.md#your-data-from-excel).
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
the items it refused again at once, and so does a change in what an element or a list holds (`content('Buffer') < 5`). A condition that
reads something that changes with no event (`now() >= 480`, a table, a team's state) needs a **Retry** action of the receiver in a reaction on a clock signal. A Queue released on command and its **Release** action remain the gate that counts items. A max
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

**A cross-belt sorter**: the *Cross-Belt Sorter* preset, one element given by its straights, radius, carriers and chutes;
what is drawn follows those sizes. Its Next Elements are its chutes' in order; an item goes down the chute of its
`route`, one with 3 rounds or no destination down the reject chute, and a full chute's items go round. A chute of length 0 is no chute: straight into
the next element, or round again. In a model file it
is the element type `CrossBeltSorter`; in both, the model runs it as a loop of conveyors with carriers, cut at the chutes
([architecture §3.26](../architecture.md)).

**Trucks of what was consumed**: a Base-Stock Replenisher in front of the storage (SKU table with pieces per pallet and
initial pallets, `truckloadSize`, `leadTime`, optional `unloadingWindows`): every pallet retrieved from the storage is
consumption, and each full truckload of consumption is ordered.

**Totes to the line by tugger train**: pack the pieces into totes — a Combiner per SKU whose main input is a Source of
empty totes (`itemPrefab` = the tote; a short constant inter-arrival keeps one always waiting), the pick face its
component input (`requirements = 4`) and `batchMode` on, so the pieces travel inside the tote — keep the full totes in a
depot queue, and a Milk Run with one tour type (flows depot → stop → line-side unpacker, `maxPerTour`) takes them to the line side
and collects the empty totes from a queue at the stop (`emptiesOrigins`). At the line a Line-Side Unpacker hands the pieces to the
station one by one and sends the empty tote to that queue.

**A tote-based fulfilment centre**: the Intralogistics pack's fulfilment presets place its pieces, each wired inside:
a *Shuttle AS-RS Aisle* (a shuttle per level, level buffers, in / out lifts; called totes leave through its output
with the caller's name in `dest`), a *Tote Spur Module* (pop-up divert onto a spur and merge back), a *Tote Picking Station* (two
put places by the batch's `side`), a *Put Wall + Packing Benches*, a *Single Bench*, a *Decant Station* (cases into
totes as stock), a *Cross-Belt Sorter*, a *Dispatch Dock* (roll cages released at the cut-offs, the trailer leaving at
the departures) and the *Fulfilment Waves* that release the batches and orders. Connect them with tote lanes routed by
`item.dest` and route each wave's queue on to its stations. The example `Assets/SimuLean.Packs/Showcases/Scenes/Fulfilment_Centre.unity`
(reference model `fulfilment_centre`) is built this way: four shuttle aisles of 12 levels, six goods-to-person stations,
two put walls, four single-line benches, a cross-belt sorter of 82 carriers into 22 cage chutes, decanting at four
receiving doors and four dispatch trailers, about 560 orders an hour.

**Goods to person with shelf-lifting robots**: the Intralogistics pack's presets — a *Pod Storage Field* (cells of one
pod, each on its own node, placed under the transport network), *Shelf Pods* connected to it (the pods of the start,
their stock on labels `stock_<SKU>`), a *Pod Picking Station* (its stock input takes the pods, its main
input the order totes), a *Pod Replenishment Station* for pods running low, a *Robot Charger* for each place under the network and a
*Mobile Robot Fleet* carrying the pods (its chargers in *Energy ▸ Chargers*, its parking nodes). Give the network a
node capacity of 1 so the fleet's deadlock avoidance has nodes to look at, and keep the robot under its pod through
the bay with *Transport By ▸ Release* = *When Item Leaves*. Watch the station's lines per presentation
(`pick_lines` / `source_containers`), the fleet's charging and the forced deadlock resolutions. Let each station call its
pods (`callAhead`, `callOrdersAhead`) and hold several orders on a put wall (`openOrders`): see the Picking Station in
[elements.md](elements.md#picking-station). The example `Assets/SimuLean.Packs/Showcases/Scenes/AMR_Warehouse.unity` (reference
model `amr_warehouse`) is built this way: 36 robots, 120 pods, six stations with eight open orders each, chargers and a
one-way grid with deadlock avoidance.

**Kit supply to the line, with teams**: trucks as a Source (24 bins every 24 min, `part = id % 4`) → a receiving dock Queue
(24, `transportBy.team` = a forklift team) → an inbound `Pallet Rack` (Storage, carried by the same forklifts) that
publishes its stock to a list → a supermarket put-away Multi-Server (2 at once, 30 s, `processBy.team` = two pickers)
pulling from that list → the supermarket, a carton flow rack (a Storage of 10 lanes of 4, FIFO, `releaseAfterDwell`
on: each bin passes on once put away; `putAwayByTransport`, carried by the pickers) → the `Tugger Train` (Intralogistics:
team of two tuggers, `capacity` 8, `trains` 2, `departure = Schedule` every 360 s, load and unload 15 s, one stop and
one flow per station, `filter` `part == k`) → a `Line-Side Rack` (Intralogistics: each bin split into 4 kits) per
working station, listed as that station's `feeders`.

**Sequenced supply (JIS)**: a Call-Off Point on the line's feed emits an order per vehicle; a Sequencing Station fills
carriers in that order; the Paced Line fits the parts at its stations and stops when one is missing. See the reference
models `call_off_buffer_line` and `sequencing_station_lot`.

**A car plant from the Automotive presets** (`simulean_types pack=Automotive`; switch the pack on in the Library tab). The
example `Assets/SimuLean.Packs/Showcases/Scenes/Automotive_Plant.unity` and its reference model `automotive_plant`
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
| `Selectivity Bank` | a Resequencing Bank drawn as a high-bay body store (a bay of 8 compartments per lane, its `Way_In` / `Way_Out` at the infeed / outfeed) with its stacker crane as a resource: a *Body Store Cranes* team of one under it, the points `Store Infeed` / `Store Outfeed` | 6 × 8, `SameGroupTail` on `colour`, `sequenceLabel = seq`, `maxWait` 900 s; `transportBy` the crane (3 m/s, 6 s per take or set-down), which takes each body from its compartment to the outfeed; the put-away is the transport of an infeed lane of capacity 1 (`location` `Store Infeed`, `transportBy` the crane) |
| `Body Store Cranes` | a resource team of one body store crane | Straight, `speed` 3 m/s, `members[0].loadTime` / `unloadTime` 6 s |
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

**A container terminal from the Ports presets** (`simulean_types pack=Ports`; switch the pack on in the Library tab).
The presets take their values from the reference model `container_terminal`
(`Assets/SimuLean.Net/Testing/ReferenceModels.ContainerTerminal.cs`, synthetic data): one ship call worked by six quay
cranes, lifting AGVs on a one-way apron, ten yard blocks with twin stacking cranes and a truck gate. Positions are the
reference model's (metres, +X from the sea to the land, +Z along the quay), measured from each preset's origin. A preset
places its elements and their points; the wiring between presets and the AGVs' network are the scene's.

| Preset | Places | Keys it sets |
|---|---|---|
| `Container Ship` | a Storage System at its berth node, with its bay plan as a child table | 23 bays of deck (19 rows) and hold (17 rows) stacks as `laneGrids` (Lifo, 9 high), the hatch-cover seats and their apron park lanes, `lanePoints`, `contentsFrom` (1 500 imports, 46 covers), `putAwayByTransport` off (the block's halves too: as the reference) |
| `STS Cranes` | a team of 6 quay cranes with their homes, and under each crane two Queues riding on it (`ridesOn`, a place per bay: *Out* 3 to the AGVs, the fullest first; *In* 5 from them, only its crane's boxes) | Axes 3.67 / 1.5 / 0.75 m/s one after the other, 30 s a lift, `useRail` (Z, gap 25 m, 20–400 m) with a zone per crane; `craneView`: fixed geometry, following the rail, trolley −31.25 … 77.25 m (sea on +X), the boom raised after 10 min idle |
| `Quay Sequence` | the cranes' work list as a data table (`Stowage Plan`: per bay deck discharge, covers off, hold discharge and load, covers on, deck load, a lashing pause) | on the ship (the menu's context, or the scene's only *Container Ship*): `workSequence`, `lookAhead` 5, `dualCycle` off |
| `Container AGV Fleet` | a team of 16 lifting AGVs (from the Core *AGV Fleet*) and two view-only reactions on its members: the `Deck` up 0.3 m while a box is loaded (`Loading`), down while it is set down (`Unloading`) | Network, traffic `Avoid`, 5 / 4 m/s, 5 s a quarter turn, 30 s a lift, resource first by `|distance`, parked when idle; batteries of 150 kWh (2 / 15 kW, charge below 30 % to 80 %, opportunity below 50 %, 200 kW chargers) — list the scene's parking and charger nodes |
| `Container AGV Charger` | a Transport Node with the charger model, its dock on the node | — (list it in the fleet's `energy.chargers`) |
| `ASC Block` | a block as a sea half and a land half (two Storage Systems on one rail, each with its stock table), their twin stacking cranes (a child team), three sea-side racks (an *In* and an *Out* Queue each), the land half's stock list, two truck lanes (a pickup Combiner pulling `kind == import` from the list, a delivery Separator into the land half) and their roads | 20 slots × 9 rows of stacks of 4 (`laneGrids`, `lanePoints`), the placement and retrieval scores, `relocationPolicy` ClosestSpot; Axes 3.33 / 1.0 / 1.5 m/s, rail X (gap 29 m) with the sea and land zones, `craneView`: fixed geometry, following the rail; 300–1 200 s in a truck lane; each lane's point `Lane 01 Pickup Bay` / `Delivery Bay` |
| `Truck Gate` | a pre-gate Queue → an in-gate Multi-Server; an out-gate Multi-Server → the truck exit Sink | in-gate 4 lanes (90 / 180 / 360 s), out-gate 2 (30 / 60 / 120 s) |
| `Truck Appointments` | three Sources on schedules (pickup trucks, delivery trucks, their boxes; each with its table) and the Combiner that loads each delivery truck with its box | 1 210 trucks a day, peaks of 85 an hour, labels `kind`, `block`, a box's `id`, `line` and `reefer` |

Why two halves per block: a storage either publishes its stock to a list (the trucks' pulls) or delivers its retrievals by
connection (the look-ahead's boxes to the racks), not both; the sea half and the land half share one rail, so the twin
cranes still never pass. Wire the ship's transport to the quay cranes, its `lookAheadFrom` to the blocks' sea halves, each
platform *Out* to the racks' *In* (and each rack *Out* to the platforms' *In*) with the AGV team as their transport, the
gate's in-gate to every block's two roads and every road out to the out-gate, and the appointments' pickup trucks and
loaded delivery trucks to the pre-gate. The reference model's KPIs (moves per crane hour, AGV utilisation and empty share,
rehandles, truck turn) are the scene's KPI records. Every box of the tables carries its shipping line (`line`: eight
fictitious lines and the leasing pool `LSE`) and `reefer` (0 / 1): a view-only reaction on *Item Entered* of the ship, the
blocks' halves and the delivery boxes colours them — a *Set Item Look* action per line (*Only if* `item.line == 'AZR'`,
the variant `'White'` tinted with the line's colour), `'Grey'` for `LSE`, `'White'` untinted for the reefers last.

**A baggage hall from the Airport presets** (`simulean_types pack=Airport`; switch the pack on in the Library tab). The showcase
`Airport_Baggage` is the whole of it: a day of 90 departures. The presets are its pieces, with generic values.

| Preset | Places | Keys it sets |
|---|---|---|
| `Check-In Desk` | a Multi-Server on the desk model | one party, log-normal 110 s (SD 45 s); add the agents' team in `processBy` |
| `Baggage Screening Machine` | a Conveyor as long as the machine's belt, and a view-only reaction on its lamps | 0.30 m/s, `entryPitch` 1.60 m (675 bags an hour), `entryLabels` `alarm = rand() < 0.2` |
| `Two-Level Screening` | the machine, a Separator that copies the image of a marked bag, a decision belt of 23.5 m beside the clear line, two operators and two reactions | 44 s to decide while the bag travels; a review takes 22 s (SD 8 s) and clears 60 %; an image not taken in time is dropped |
| `Make-Up Carousel` | the cross-belt sorter with plates, and its slide | 34 places at 0.5 m/s, `routeLabel` `side`: 0 = the far pick-up point (`chutePositions` 22 m), 1 = the near one (7 m), both measured along the loop from the start of its first straight (the bags land at 2.7 m); no limit of rounds; the slide admits a bag while fewer than 30 are on it |
| `Baggage Tractors` | a team drawn as electric tractors | 2 m/s |
| `Baggage Trains` | a team whose members are a tractor and three carts | 2 m/s, `capacity` 3 with `rounds = SamePickUp`: a load on each cart. The three carts are part of the member's model, not a setting: for another number build the train ([resources](../agents/topics/resources.md), *A tractor with carts*) and set `capacity` to match |

1. **Arrivals.** A Source on a schedule makes the parties, from a table with the flight, its departure and the bags of each party.
   A Delay gives each party its own time before the departure: it is a real time, so its items are hidden, not left out.
   For travellers with their cases beside them, join both in a Combiner (`visualMode=Attach`), the main item with the prefab
   `Prefabs/Items/Traveller` of the Airport pack, which has its load on the floor at its side (its `LoadSocket`), and the cases with an upright model
   (`Suitcases/Suitcase_Cabin_Upright`, `…Medium_Upright`, `…Large_Upright`). Any other person carries what is joined to them on top, unless given such a child object.
2. **Check-in.** A Queue in a serpentine → the desks → a Line-Side Unpacker that takes the bags out of the party → the collector belts.
3. **Screening.** The belts → one `Two-Level Screening` per machine. *Clear Bags* goes on to the sorter; *To Next Check* to a belt, a Queue
   and a Multi-Server of search officers, and from there back to the line. Set the share of alarms in the machine's `entryLabels`, the
   share cleared in *Image Split*'s, and the operators in *Image Review*'s `capacity`.
4. **Sorter.** A `Cross-Belt Sorter` (Intralogistics) with the look `TiltTray`; a label written on the main line, `route`, says the outlet: the
   carousel of the flight, the store when it is not open yet, manual coding when the tag was not read.
5. **Early bags.** The store of the `Shuttle AS-RS Aisle` preset: a retrieval list pulls each bag when its flight opens.
6. **Make-up.** One outlet → the *Slide* of a `Make-Up Carousel`. Its *Loop* gives the bags of `side` 0 and 1 to its two Next Elements, a
   Stacker each, whose handlers (`processBy`) load the carts. What stands at a point decides by its admission which bags it takes, such as
   those of the flight it has open; the others go on turning. Set `nodest` to 1 on what must leave as left over.
7. **Trains.** Release the Stacker when the flight closes and give its Queue `transportBy.team` = the `Baggage Trains`, on a one-way
   Transport Network. With traffic control set `vehicleLength` = 16.1, the length of the train. The carts follow the tractor in the bends.

Three things to know. **A full loop cannot turn**: every bag waits for the next place, so keep some free, as the slide does.
**A decision taken on the move** needs the bag to be on its belt a little longer than the decision may take. **A bag and its image**
are told apart by when they were made: `item.created >= item.shown` holds for the copy only.

## Time

**A transit, a cure, a wait without capacity**: a Delay (every item its own time, all at once). **A tank or an oven of so many places**: the same Delay with *Capacity* set (finished items keep their place until they leave).

**A conveyor**: the *Conveyor* moves its items: length ÷ speed to reach the end (6 m at 0.3 m/s as placed, 20 s), and they wait there one behind another when it is blocked. The *Accumulation Lane* has a length and no travel time: where only the room
counts. An item takes the entry until it has moved its own length and the gap.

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
members with `travel=Abstract` (the Library's *Resources & paths ▸ Token Pool* preset, or `simulean_add_element type="Token Pool"`, then
its members; or `simulean_add_team name=ZoneTokens members=3 travel=Abstract`), requested by each
station of the zone (a requirement of that team, `processBy.acquire = InOrder` when it is taken before the station's own
operators) and released when the item leaves the zone. The waits, the utilisation and `maxWait` work as for any team, and
`simulean_diagnose` shows who holds the tokens. ⚠ Not a counter property raised and lowered by reactions: that gate is
checked at one instant and can be exceeded (two items admitted at the same time).

**AGVs, forklifts, cranes**: a team of carriers and `transportBy` on the sending element; a transport network
(nodes + tracks) or a travel matrix gives the travel times; elements need a `location` node.

**Several loads per trip** (a lorry, a trolley, a lift): the team's *Capacity* and *Rounds* = *Same Pick Up*, and the *Load Size* of what is sent (`item.kilos`; empty = 1). *Fill Wait* makes it wait for more before it leaves. Compare `round_loads_avg`
and the waits: a full lorry is also a late one ([all the options](../../Assets/Docs/Resource_Primitives.md#6-who-chooses-task-first-resource-first-or-a-batch-fleet-allocation)).

**Deliveries by road**: a network from a map, with its speed limits, and lorries that take the fastest way: [Road_Networks.md](../../Assets/Docs/Road_Networks.md).

**Which vehicle takes which order, decided by your own method**: a planner, in Python or C#: [Planners.md](../../Assets/Docs/Planners.md), which starts by saying when you do not need one.

## What flows

**A tank, a filling line, a process in litres per hour**: the elements of the *Continuous* pack, together with the others in the same model: [Continuous_Processes.md](../../Assets/Docs/Continuous_Processes.md).

## Running and measuring

**A fair comparison**, in five steps:
1. *Does the model start empty?* If the real system never does, give a **warm-up**: the time after which the queues stop growing. Draw the content of the main queue over time (*Series Interval* on the clock) and take it from there, with a margin.
2. *How long?* Several times the warm-up. A system that closes each day is run one day, from empty, with no warm-up.
3. *How many replications?* Start with 10. The interval halves with four times as many: stop when it is smaller than the difference that would change your decision.
4. *The same seeds in every scenario*, which is what the Experimenter does: they meet the same arrivals, and what remains is the effect of the change.
5. *Compare run by run.* With the same seeds, take the difference in each replication and its interval: if it does not include 0, the difference is real, although the intervals of the two means overlap. The comparison of layouts gives it, and so does *Compare* in the
   [*Experiment* page](../../Assets/Docs/Headless_And_Experiments.md#let-others-try-the-model-the-experiment-page-in-play) of Play; through an agent it is `compareTo=<scenario>`.

**A warm-up and replications**: `warmup = 480`, `replications = 10` — read `{mean ± halfWidth}`, not one run.

**Stop when an order is complete**: `StopAt = Exit`, `StopAtCount = 500` on the clock; the makespan is
`model.makespan`.

**Time in system per product**: on the sink, `tallies = tis = age`, `tallySplit = type`; metric
`Exit.tally:tis[*]:mean` (over every product the Sink gives it built in: `Exit.tis_avg`).

**A KPI in working days**: `derived = days=span/16` (16 working hours a day), with `span=model.makespan`.

**Why does my model stop moving?** See [when a model does not do what you expect](troubleshooting.md). Through an agent, `simulean_diagnose`: what each element holds and waits for, the requests nobody
serves, the resources and what they do.

**Compare designs**: one call with `factors=Buf.capacity=2|4|8;team:Operators.members=2|3`, a `where` to drop combinations,
or hand-picked `scenarios`. **Find the best**: `simulean_optimize_start` with the parameter ranges and a fitness.

**In which order do the works go, and with how many crews?** One Assembly Station with the plan, `factors=Site.taskOrder=*;team:masons.members=1..3`, `metrics=end=model.makespan`,
`fitness=-end_p80` for the end that 80 of each 100 runs do not pass. Compare it with the simple rules (`Site.taskRule`) on other seeds before you believe it.
