# Changelog

SimuLean follows [semantic versioning](https://semver.org/) for its features; while the project is young, a minor
version may still change model keys or scene formats — each such change is listed under **Breaking changes**, with what
to do. Seeded results may change between minor versions when a random stream draws differently.

1.1.0 and 1.2.0 were development milestones, not released separately: 1.3.0 is the first release after 1.0.0 and
contains all three sections below.

## 1.4.0 — 2026-11-29

Two showcase models, an automotive plant and an AMR goods-to-person warehouse, with the engine and view pieces they
needed, and the example scenes reorganised into tutorials, showcases and packs.

**Breaking changes**

- **The example scenes are reorganised.** The showcases (`AMR_Warehouse`, `Automotive_Plant`) are in
  `Assets/Scenes/Showcases/`. The tutorials are in `Assets/Scenes/Tutorials/`, numbered in reading order:
  `01_MM1` (was `Validation/MM1`), `02_ChoiceLogic` (was `ChoiceLogicDemo`), `03_Reactions` (was `ReactionsDemo`),
  `04_Lists` (was `ListsDemo`) and `05_Workshop` (was `LibraryExamples/Workshop_Advanced`). The sector packs' examples
  are in `Assets/Scenes/Packs/` (`Hospital_Emergency`, `Shipyard_Library`). `Assembly_Kitting`, `Factory_3DModels`,
  `Setup_Changeover`, `Warehouse_ToLine` and `Workshop_Resources` are removed, with their rebuild menus: the
  showcases and the tutorials cover what they showed (the reference model `warehouse_to_line` stays). A copy made
  from an example keeps working; open the examples from their new folders. The SimuLean window lists the tutorials
  first, then the showcases and the packs.
- **Kit sockets and parts lost their `.001` suffix**: the dip tank exit's `Path_1` / `Path_2`, the overhead hanger's
  `BodySocket`, the turntable's and the oven door / window modules' `SkidSocket`, the block workspace's `BlockSocket`
  and the building kit door's `Leaf`. A field that names one of them with the suffix must drop it.
- **The runtime HUD replaces the dashboard window and the old inspector window.** The dashboard's charts show in the
  HUD's charts strip; its window, corner and columns settings are gone (nothing to set). The selection drawer keeps
  the inspector's settings and contributors.
- **Large studies are refused before they start**: over 10,000 scenarios or 100,000 runs (a search: one iteration's
  runs). Raise `maxScenarios` / `maxRuns` (commands, study file, Experimenter, SimuLean window ▸ Settings) on purpose.
- **Seeded results change** for existing models that use any of these (fixes; re-run comparisons and baselines):
  - an admission condition that reads an element's content or a list (it is now checked again when they change);
  - a conveyor (Length-Limited Lane with a speed) offered items closer than an item length + the gap;
  - a warm-up with a storage system, pick face, base-stock replenisher, call-off point or a paced line's call-off
    orders (their counters now restart at the warm-up);
  - a pass-through storage whose output is carried (all due loads are offered at once);
  - a Picking Station with a transport (its stock and returns ports are now carried ends);
  - a Grid team serving an element without a location node (members now travel to it);
  - member homes or parking nodes on a straight-travel team (they were ignored).

**Agent interface**
- The layout and the views as text: `simulean_model section=layout` / `section=view` report overlaps, floating objects,
  items not drawn, pose jumps, askew containers…; `simulean_capture at= until= check=true` checks a moment or a span.
- Layout by parameters: `simulean_move action=arrange`, `near= side= gap=`, `rotY=`, rows; `simulean_place_model
  action=dress` (hall, doors, crane runway, decoration by role), placeholder boxes, `action=check` (a 3D model's size,
  sockets, LODs); `hiddenParts` on stations and placed models.
- Presenting: `simulean_view`, contact sheets, whole shot lists, an automatic tour, tracking shots (`follow=`), per-shot
  `views=`, `hud`, `kpis` and an end card; `simulean_hud` sets and reads the runtime HUD.
- Studies: counted before they are enumerated; network capacities and `Expression` distributions as factors; runs write
  their state timeline and job trace and compare with a recorded history (`compare=`).
- Reading a model: `simulean_vocabulary section=statistics`, one list item in `simulean_params`, paged `simulean_types`,
  `param('Element', 'key')` and `worktime(a, b)` in expressions, `Owner.Port` paths, more statistics as KPI paths.
- Examples kept apart from copies (`maintain=true`), missing prefabs removed and warned about, clearer answers; agent
  guide topics for presenting, replaying a history and the goods-to-person warehouse.

**Engine**
- Traffic on transport networks: node and track capacities with node reservation, `trafficDeadlocks = Avoid` with a
  certified check, `speedLoaded`, `turnTime`, a `segments` table, traffic statistics as study metrics and KPIs; large
  networks 1.7–3.3× faster.
- Fleets: `assignment` (`TaskFirst`, `ResourceFirst`, `Batch`) and `IAssignmentRule`; member homes, shared parking,
  `parkWhenIdle`; batteries and chargers (`energy`); carriers that stay with their load (`transportBy.release =
  WhenItemLeaves`); distance and energy results.
- Goods-to-person: storage lane scores (`placementScore`, `retrievalScore`, `scorePulls`), several I/O points,
  `deliverToLane`; Picking Station source containers with faces, calls (`callAhead`, `callOrdersAhead`), a put wall of
  open orders (`openOrders`); `pullsInTransit`; storage and picking results.
- Car plants: the Resequencing Bank (planned sequence or colour runs, `minStock`, `laneTravelTime`, a crane team);
  paced line stations worked by operators (`workTime`, `operators`, `crew`).
- Elements: a Delay's `Capacity`, a Source's `itemsPerArrival`, a conveyor's `moveUpAtSpeed`; a tugger train loads rack
  bins at their locations; dynamic milk runs no longer hang.
- Model KPIs (`kpis`), KPI display records (`KpiDisplay`), KPIs in time series, 95th percentiles, `utilization_onshift`.
- Logic and calendar: view-only or model reactions with new signals (*Process Started*, *Item Ready*, *Item Blocked*,
  *Indexed*); a job's named crew (`processBy.crew`); dated extra shift windows (`extraWindows`).

**Unity**
- A new runtime HUD: KPI tiles with targets and trends, stations ranked by how much they constrain the flow, queues,
  teams, downtime, a selection drawer, data tables, charts, run settings and a headless run, presets and themes.
- Visual reactions: view-only actions (*Move Item*, *Turn Item*, *Animate Part*, *Attach Item*, *Set Item Model*…)
  drawn as timed chains in model time on every element view; the core element views keep their plain layouts.
- Item views: a Delay drawn as a conveyor, colour bank lanes drawn as conveyors, item carriers, item look variants,
  carried loads that keep their heading; walk grids baked from the scene's models, people and forklifts on the floor.
- *Network Floor Markings* and a *Congestion Heat Map*; Recorder takes with the runtime HUD and an end card, playing by
  hand no longer records; the *Showcase Look* tool, soft shadows, more natural people.
- View fixes: pods and containers on their robot and square to the operator, tugger trailers, Separator copies, crane
  set-downs, turntable decks, ride-ins without jumps, mouse-wheel zoom in players, pen / touch input, faster views.

**Project**
- The showcases *Automotive Plant* and *AMR Warehouse* (36 robots, 120 pods, six put-wall stations), each with its
  model card, a Recorder tour and a reference model (`automotive_plant`, `amr_warehouse`).
- The Automotive pack (hidden by default), goods-to-person presets in the Warehousing pack, *Transfer Conveyor* (Core)
  and *Line-Side Rack* (Manufacturing); new 3D models for car plants and goods-to-person warehouses.
- The Blender pipeline checks a model against its spec (`--look`, `--baked`); the README shows the showcases;
  SimuLean is archived on Zenodo with each release; `CONTRIBUTING.md`.

**Code and tests**
- The test gate runs on Windows, macOS and Linux, and CI runs the standalone suites on the three systems.

<details>
<summary>All changes in detail</summary>

- **KPI tiles say "warming up" until the warm-up ends.** Before a model's warm-up time the statistics still count the
  start-up, so a KPI over the observed time (a rate divided by the time since the warm-up) showed large negative values
  on the runtime HUD and in video takes. Every tile now shows *warming up* (no value, status or trend) until the
  warm-up's end, and values from then on; `simulean_hud` reports `warmingUp` per tile. Presentation only: results,
  studies and exports are unchanged.
- **A colour bank can keep a stock to sort from.** New *Min Stock* (`minStock`, 0 by default) on a Resequencing Bank
  with *Group Runs*: a new colour run starts only once the bank holds that many bodies (or is full, or a front has waited
  *Max Wait*); the run of the last colour goes on below it. Without it a bank before a booth faster than its arrivals
  stays nearly empty and colours barely group. New *Spread Over Empty Lanes* (`spreadEmptyLanes`, off by default): a body
  that needs an empty lane takes the one empty the longest instead of always the first. The bank reports the bodies per
  lane (`lane_entries:0`, `lane_entries:1`…). The automotive plant's Paint Queue keeps a stock of six and spreads: about
  160 colour changes a shift instead of 234, about 0.9 jobs/h fewer and 2–3 more bodies in progress (see the model card).
- **The automotive plant's bodies ride a conveyor into the body shop.** *Body In* was a plain queue: with Weld 1 free a
  body reached it in no time and the rail showed bodies only when they piled up. It is now a skid conveyor (30 m at
  0.5 m/s, five bodies, rolling up at its speed) from the order release to Weld 1's entry: each body rides about a minute
  to the cell.
- **The colour bank's lane fronts reach the paint booth over a cross transfer.** Bodies in the lanes not in line with
  the booth used to ride to it across the floor. The automotive plant now has a *Booth Transfer* in front of the lane
  heads (a one-body Multi-Server, 24 s, its strands of skid roller beds): the bank releases a front onto it, it rolls
  forward off its lane and across to the booth's axis, and the booth takes it straight in; the booth stands 6.2 m
  further on and its outfeed conveyor is shorter (19.2 m, the same transfer time). Results change slightly (see the
  model card).
- **A tugger train loads a rack's bins at their locations.** A storage set to deliver to the lane (`deliverToLane`)
  whose output is a milk run now keeps each released bin at its location until the train loads it, as it already did
  for a transport team on the connection; before, its own team carried every bin back to the I/O point, where they
  piled up. The automotive plant's supermarket is now shelving of 40 one-bin locations beside the tugger depot, filled
  by the pickers carrying each bin from their station; its trucks are called off only while the inbound rack has room
  for a load (two reactions stop and resume them), so loads no longer wait at the dock and in front of a full rack.
  The floor row of waiting loads in front of a storage's I/O point is removed (`ioRowOffset`). Seeded results of a
  storage delivering to the lane into a milk run change.
- **A walking person stays on the floor at a shelf level.** An operator walking straight to or from a shelf location (a
  storage lane's automatic point) walked up into the air; it now stays on the floor of its home point and reaches up.
  Other raised points keep their height. View only.
- **A person picks from the aisle, not from inside the shelf.** A storage's new *Lane Access Offset* moves the automatic
  points of its lanes that far along its Z, to the side it is reached from (0, the default, keeps them at the lanes: a
  stacker crane). The automotive plant's pickers now stand behind the supermarket shelving. Travel distances change.
- **A conveyor's standing items can roll up at its speed.** New *Accumulated items move up at the speed*
  (`moveUpAtSpeed`, off by default) on a Length-Limited Queue with a speed: when the item ahead leaves, the one standing
  behind it travels the freed distance at the conveyor's speed and may leave only once it reaches the end; off, it was
  at the exit at once (and drawn jumping a pitch). Seeded results change only where it is switched on. The last body
  rolling up keeps the entry covered until it is a body length and the gap past it, so the next body no longer comes
  in on top of it. A body still travelling that has caught up with the one ahead rolls on from its place too: it snapped to
  the exit and left at once (the automotive plant's line buffer drew it inside the body riding into the line).
- **Playing a scene by hand no longer records a video.** A Recorder is now placed with its component switched off, and
  the example scenes ship theirs off: before, an enabled Recorder turned every Play into a take — the clock slowed down
  as it neared the Recorder's start time, stopped there while frames were written to `Recordings/`, then went on. A
  take from `simulean_record_start` still switches it on for its Play; tick the component to record by hand.
- **The automotive plant's body store takes bodies along its aisle.** A *Store Turntable* at the end of the store
  infeed, in the crane's aisle, turns each body (it came in across the aisle) to lie along it, as the compartments hold
  it, and the store crane takes it from there; before, the crane carried it across and it snapped round in its
  compartment. The paint colour now shows when the booth's process ends, the body still inside it (it showed on
  entering the booth), BIW Conveyor 1 starts at Weld 8's exit and Weld 8 rides each body in. Results change slightly
  (see the model card).
- **A colour bank's lane no longer rolls a body into the one that has just left it.** A Resequencing Bank drawn as
  conveyor lanes (`laneView = Conveyor`) kept the next body a pitch behind the bodies on the lane only: a released front
  that its receiver still drew at the lane head (a transfer waiting for the station ahead to clear) had the next body
  roll into it. The lane now keeps its next body a pitch behind a body that left until the receiver has moved it a
  pitch on or off the lane. View only.
- **A resequencing bank's lanes can take time to roll down.** New *Lane travel time* (`laneTravelTime`, default 0): the
  front the release rule chooses leaves only that long after it came in, so a body that finds its lane empty no longer
  crosses the whole bank at once.
- **A conveyor is aimed at its entry.** A reaction's `Next.Take` and a ride-in onto a Length-Limited Queue now aim where
  it draws an item that comes in (its entry; with no speed, the tail of its accumulation), not its middle.
- **The automotive plant's turntables roll their bodies off themselves.** The seven turntables that hand a body to a
  conveyor or another turntable take 28 s (were 12): they roll the body on, turn it and roll it off to the next element,
  so a deck frees only once its body has left it, and turn the empty deck back when it has gone. The Bank Conveyor,
  shorter than a body, is replaced by a roll across from one bank turntable to the other; the colour bank's lanes take
  42 s to roll down; every conveyor moves its standing bodies up at its speed. Results change slightly (see the model
  card); the baseline of the reference model `automotive_plant` changes.
- **The HUD updates its panels in place.** Every half-second refresh rebuilt every panel, tile and row, a 20–40 ms frame;
  it now keeps them and changes only their texts, colours and bars, adding or removing rows when their number changes.
- **The SimuLean window no longer repaints at every hierarchy change in Play.** A run creating and destroying items
  repainted it every frame (4–20 ms); in Play it now repaints at most once a second for them.
- **A reaction's statistics are KPI display paths** (`reaction:Id.fired`, `reaction:Id.not_met`), as they are study
  metrics.

- **A turntable's deck never turns under a body still on it.** A body leaving a Skid Turntable rolls off on the conveyor
  after it, its rear over the deck for a while; the deck used to turn back as soon as the body had left, under it, and
  the next body could ride on at an angle to the deck. The *Skid Turntable* preset now has one reaction: the next body
  rides on once the deck is clear, the deck turning back with it, then deck and body turn together; the deck stays
  turned between bodies. The automotive plant's turntables (and its second repaint turntable, which had no turn) follow
  it. View only: results unchanged.
- **A forklift on a walk grid stays on the floor.** Driving to a pallet rack's upper level, a grid vehicle rose to the
  level's height and drove through the air; it now drives and stands on the grid's floor and lifts its forks to the
  level. Travel times are unchanged (they were floor distances already).
- **The Automotive pack's *Skid Transfer Conveyor* preset is removed.** Bodies between two areas ride *Skid Conveyors*
  and *Skid Turntables*, each with its own blocking; the general *Transfer Conveyor* (Core) stays.

- **Colour bank lanes roll their bodies.** A Resequencing Bank can draw its lanes as conveyors (*Lane View* = Conveyor,
  view only, results unchanged): a body rolls on to its place at the *Lane Speed* when its lane moves up instead of
  jumping a pitch, and comes in square to the lanes — along them to a transfer behind the tail, across to its lane, into
  it — never diagonally. The new Automotive *Colour Bank* preset (4 roller-bed lanes of 4, colour runs of up to 10)
  draws it so. A ride-in can now come in square to its element too (Move Item with motion *Square*: across the element's
  flow onto the place's line, then along it), so a body leaves a bank lane straight into the booth.
- **A crane's load is set down where it is set down.** In a fast run a stacker crane could leave the body it was
  unloading metres back along the aisle; it is now drawn at its compartment or outfeed from the first frame past the
  set-down.
- **A Skid Conveyor placed at its default length gets its roller beds** (before, only after its length was changed).
- **Faster storage views.** A rack lays out again only the lanes whose loads changed, and a crane measures a carried
  load once, not every frame.

- **Colour sorting in the Resequencing Bank.** A new *Release Rule* (`releaseRule`): *Sequence* (the default, unchanged)
  restores the planned order; *Group Runs* forms blocks of one colour before a paint booth — whenever the next element
  takes a body, the bank sends the colour of the last body again up to *Max Run* bodies (`maxRun`, 0 = no limit), else
  the colour with the longest run at its lane fronts; a body that has waited *Max Wait* at its lane front goes first.
  With *Same Group Tail* an arriving body starts a new lane before it mixes colours.
- **A pass-through rack feeds a milk run.** A storage set to release its loads after the dwell (a carton flow rack)
  offered a milk run one bin at a time, so each tour carried one bin and a train waiting for a full load never left —
  the line starved. Carriers (a milk run, a transport team on the connection) are now offered every due load at once;
  each keeps its place in the rack until it is loaded. Seeded results of a pass-through storage whose output is carried
  change; a plain connection is unchanged.

- **Dynamic milk runs no longer hang the run.** A Milk Run with dynamic tours whose flows start at origins listed in no
  stop's pick-ups (the layout of fixed tours) called the train to the depot for those carriers but never loaded them, so
  the run never returned. The train now loads them at the depot; and a train that cannot serve the request it chose at
  the stop it is at waits for the next change (a new carrier, room at a destination, a delivery) instead of choosing it
  again at the same time.
- **Ride-ins end on their place.** A ride-in to a station's work socket that the item before is still drawn on (the
  conveyor after the station keeps it there while it is blocked) now starts at the latest when the ride still fits the
  body's stay, so the body is in the station before it leaves; before, it stayed where it was for the whole stay and
  then jumped onto the next conveyor. A ride-in onto a moving conveyor (Move Item to `MySlot` on a Length-Limited Lane
  with a speed) follows the body's place as the lane carries it and ends on it, without the jump at the end or the
  over-long ride.
- **New items face the way they travel.** A source turns each new item to its flow (its front along the source's +X),
  so a body that goes straight into a station no longer stands sideways in it. A ride-in onto a moving conveyor stays on
  the body's place in fast visual detail too (before, the body stood still while the lane moved its place on, then
  jumped), and a ride drawn whole within one frame of a fast run is no longer reported as a jump.
- **The body store's crane is a resource.** The Automotive *Selectivity Bank* preset gives the bank its stacker crane as
  a team of one (the new *Body Store Crane* preset: the body store crane model, 3 m/s, 6 s to take or set down a body):
  the bank's retrieval and the put-away from an infeed lane of one body are transports by the crane, so its travel and
  fork times are model time — it can limit the flow, and its utilisation is in the results. The crane takes and sets
  down each body at its own compartment: a Resequencing Bank whose slots are points of the model (`slotNodes`, added
  when a team travelling between points carries its items) sends the crane to each body's place, chosen when the crane
  sets off, and keeps its turn in its lane; a released body waits in its compartment for the crane. The preset adds the
  points `Store Infeed` / `Store Outfeed`: make the infeed lane's capacity 1, its Location `Store Infeed` and its
  transport the crane team, and the outfeed's Location `Store Outfeed`. A Resequencing Bank can now carry its output by
  a team (`transportBy`).

- **Skid conveyors and turntables for car bodies.** Two Automotive presets build a transfer from real elements: the
  *Skid Conveyor* (a conveyor lane drawn as the skid roller beds, which follow the lane's length when it changes) and
  the *Skid Turntable* (a one-body Multi-Server on the turntable model whose deck turns the body 90° and turns back once
  it has left; a body on the table keeps the conveyor before it waiting). The *Curing Oven* lays rails across the gap
  between its two turning chambers. The *Automotive Plant* example joins its areas with them instead of single transfer
  delays: two turns into the dip tank, the paint queue's turntable where the repaints join, an inspection turntable that
  holds a defective body back until sanding has room, and one infeed lane at the body store's crane, which moves one
  axis at a time.
- **The speed controls work while a Recorder drives the clock to its start.** In a scene with a Recorder whose take
  starts later in the run, the run raced towards that moment and the HUD's speed buttons, slider and + / − keys had no
  effect: the approach set its own speed again every frame. A speed the user picks now applies on the next frame; the
  run still goes on to the take's start at that speed, and the take and the clock afterwards keep it.
- **Seats fitted where they belong.** The `CarBody` has seat sockets on its cabin floor — `SeatSocket` (the front row's
  centre), `SeatSocket_FL` / `SeatSocket_FR` (driver behind the steering wheel, passenger) and `SeatSocket_R` (the rear
  bench) — and the new `JisSeats/SeatSet` model shows one car's seats as fitted (both front seats, the driver's
  mirrored, and the rear bench, sized to the cabin). The Automotive *Final Assembly Line* preset's *Seats* station
  shows it on `SeatSocket` instead of a single seat in the middle of the cabin.

- **Visual reactions hand items over without jumps.** A carry-out whose item has already moved on carries it to where
  the element it is in now draws it. A ride-in to a station's work socket waits
  until the body before has cleared it, and a body leaving a station onto a conveyor rides out through the
  station's exit. A turn alongside a move timed by a speed turns over the move (a 0.75 m/s ride-in no longer took four
  minutes). A Selectivity Bank placed by a refused or validate-only `simulean_apply` no longer stays in the scene.
  A ride-in follows its slot when the queue moves up meanwhile; a body leaving a station rides out at least 1 m/s.

- **Visual layer fixes.** A visual reaction on a Combiner (a palletizer) now sees the components entering it: its
  *Item Entered* also fires for each case coming in on a component input, so a reaction can move a case. A visual
  reaction's places resolve as the element's own (its station model first), so a decoration model placed under an
  element (a second booth beside a paint booth) no longer lends it its `WorkSocket`. A Delay drawn as a conveyor takes
  an item from wherever it was left (a reaction stopped it half-way in the element before), riding it onto its path
  instead of placing it there at once. A conveyor view's frame no longer allocates memory.

- **Hand-overs where the items are; parts that move to a place.** A reaction's `Exit` on a paced line is its last
  pitch, at the vehicle's bottom (a skillet's root, a hanging vehicle's own height), and its entry its first pitch. The
  framing station model has a `WorkSocket` on its roller bed and an `EntrySocket` / `ExitSocket`; the paint tunnel's are
  moved out, 5.2 m from the work place, so a body handed over there no longer overlaps the one inside; the inspection
  station model has an `EntrySocket` and an `ExitSocket` at its belt's ends. The Automotive *Selectivity Bank* draws the
  bank as a high-bay body store under the element — a bay per lane, its 8 compartments the lane's places, an infeed and
  an outfeed (`EntrySocket` / `ExitSocket`) — whose crane is a resource (above). Visual reactions can move a part along
  its own axis to a place (*Translate* with a place and no amount: a lift reaching an item's slot), send a part back to
  its rest pose (place `Rest`), and a part's `MySlot` is the item's own slot. The body store crane's lift is pivoted at
  the forks' seat.

- A palletizer's waiting cases keep their places on the infeed while a visual reaction moves the case ahead of them;
  they close up only once it has gone, and the arm picks a case a reaction was moving where it was drawn.

- **Visual reactions drive items on every element.** Every element view where items stay — Paced Line, Combiner,
  Assembly Station, Separator, Resequencing Bank, Length-Limited Queue, Picking Station, Pick Face, Line-Side Unpacker,
  Storage System and Storage Rack, Call-Off Point, Sequencing Station, Stacker and Erection Dock, besides the Queue,
  Delay, Agenda and Multi-Server — leaves an item a visual reaction draws to it, and places it again when the reaction
  lets it go,
  so a lift can carry a body to its compartment in a resequencing bank or a vehicle ride onto a paced line's first pitch;
  `MySlot` is a paced line's pitch and a bank's compartment. Without visual reactions they draw as before; the run-start
  warning for elements that did not leave their items to the reactions is gone.

- **A Delay drawn as a conveyor.** A Delay's new *Item View* (view only: same element, settings,
  statistics and results; not a study factor) hands its drawing to a derived view. *Conveyor*: the items travel one
  behind the other, in the order they came, along a path through the element's own model — its kit pieces' `Path_n`
  points in the order the pieces are chained (a U-turn works), then its waypoints —, as far as their stay, a gap apart,
  queuing at a blocked exit and catching up (at most twice their pace) when it frees, facing the way they go; a piece
  with a `Table` part (a curing oven's turning chamber, a skid turntable) turns them: the table meets the item aligned,
  item and table turn, the item rolls off and the table returns, one item per table. An item comes in from where it was
  drawn, without a jump. Set with `simulean_add_element itemView=` or `simulean_set key=itemView` (and `conveyor.*`).
- **The core element views keep their plain layouts.** Item motions made for one kind of plant are no longer part of
  the core element views: a Delay lays its items out as a queue's (no *Item Motion* / path, *Path Ends*, waypoints,
  turntables, ride-in), a queue's items jump to a freed place (no *Move Up Speed*), a Multi-Server places its items in
  its slots (no *Ride-in speed*, no turn to the flow), and a paced line's entering vehicle rides in from the pitch
  before the start as before. The general fixes stay: a paced line's index motion lasts a share of the takt (not of a
  stop), a pitched item is measured upright when placed, a Multi-Server measures each item once and leaves an item a
  team member carries to it. Scenes that set those fields keep the plain layouts; motions made for one kind of
  element come back as specialised library assets. The view check's *StoodStill* (paced items on a path) is gone with them.
- **Visual reactions.** New signals for reactions: *Process Started* (a station started an item's process; `signal.stay`
  = its duration), *Item Ready* (a Delay's item reached its time), *Item Blocked* (an item ready but refused, once per
  item) and *Indexed* (a Paced Line moved on, once per vehicle, with `signal.pitch`); an entry into a Delay, a
  Multi-Server, a single-job station or a Paced Line carries `signal.stay`. New view-only actions: *Move Item* (to a
  place of the element's model, straight or through `Path_*` waypoints), *Turn Item*, *Animate Part* (rotate / translate
  a named node, eased, with a return), *Attach* / *Detach Item*, *Show* / *Hide Part* and *Effect*, each timed in seconds,
  as a fraction of the stay, by a speed or for the rest, run in order or alongside the previous one. A reaction is now
  either view only or a model reaction (a mix is refused at build); a view-only reaction never schedules an event of
  its own (it still runs after a model reaction built before it on the same signal), so the model's results and event
  counts are identical with or without it, and its visual actions are absent
  from headless runs and never study factors. The logic report lists them as view only; a part or place the element's
  model lacks is warned at the run's start with the model's names.
- Library models that visual reactions drive expose a node contract, listed in each script's header and checked by
  `ModelNodeNameTests`: the dip-tank modules and curing-oven modules have a `Path_1` (the run's path is the pieces'
  `Path_*` joined in piece order), the skid turntable a `WorkSocket` on its turning `Table`, the paint booth `EntrySocket` / `ExitSocket`, and the body store's bay places are `Slot_1`..`Slot_8`
  (wall A bottom up, then wall B; they were `Slot_L<n>_A` / `_B`). New curing-oven piece `Oven_Turn`: a turning chamber
  with a skid turntable (`Table`, `WorkSocket`, `Path_1` at the corner, `Roof`); two make a U-turn whose rows are 6.2 m
  apart. `reexport_kit.py` adds or renames such nodes without a bake (`--socket`, `--rename`).
- **The 3D view draws the visual reactions.** In a scene run, each firing of a reaction of visual actions becomes a
  timed chain drawn in model time: fixed durations first, fractions scaled into the stay, *Rest* the remainder, a chain
  longer than the stay compressed to fit; paused, it stands still; faster, it keeps to model time (a speed lasts at least
  a moment on screen); in fast detail mode each action jumps to its end. A part (a turntable, a lift) carries one item
  at a time: the next item's step on it waits until it is free. The model wins: an item that leaves before its chain
  ends is let go where it is drawn; a chain on an item's exit carries it on for a moment. An item a chain has drawn stays
  where it was left (blocked, it holds there) until it leaves, unless the chain ends with *Move Item* to `MySlot`, which
  hands it back to the element's own view. The element views place no item a chain is drawing and draw exactly as before
  when the model has no visual reaction. The **ride-in** is a recipe, not a default: a reaction on the element's *Item
  Entered* with *Move Item* to `MySlot` at a speed (`VisualRecipes.RideIn`). The view check (`simulean_model
  section=view`, `simulean_capture at= check=true`, over a span with `until=`) reports what the drawing met: a **pose
  jump** at a hand-over, an item that left **late** for its chain, a **part shared** by two items, a chain **compressed**
  into its stay.
- **Automotive pack** in the Library (hidden by default; `simulean_types pack=Automotive`): *Dip Tank* and *Curing Oven*
  (Delays drawn with the kit they place, roofs open; the dip tank holds what its kit takes a skid gap apart), *Body Paint Booth* (paint tunnel with roof and glazing hidden, a setup on a colour change and a reaction that
  paints each body as it enters) and *Paint Inspection*, *Body Buffer* (bodies put on skids) and *Line Buffer*, *Final Assembly Line* (20 positions, takt 60 s, six stations, skillets and hangers, fitted
  parts hidden in the body), *Part Sequencer* and *Selectivity Bank* — the settings of the automotive plant example. New
  general presets beside it: *Transfer Conveyor* (Core: a Delay with a transfer time and a capacity) and
  *Line-Side Rack* (Manufacturing: a Separator splitting each bin into its kits). The recipe is in `docs/guide/recipes.md`.
- The curing-oven kit (`Oven_Module_6m`, its door and window variants, `Oven_Entry`, `Oven_Exit`) has a `Roof` part
  like the paint booth, paint tunnel and dip tank: `hiddenParts` = `["Roof"]` on a station or a placed piece opens the
  oven from above (roof panel, ceiling ducts and lamps, roof ducts, heater boxes and the vestibules' fan units and
  stacks), leaving the walls, columns and gas main. Sizes, sockets, levels of detail and triangle counts are unchanged (the window module: two more).
- A kit piece placed under a station (a dip tank's entry, modules and exit under its element, a decorative booth) can
  hide parts with `simulean_set object=<piece> key=hiddenParts value=["Roof"]`: it was refused as part of the station's
  model, while the station's own `hiddenParts` hides parts of its chosen model only. Setting a station's list now warns
  with the pieces under it that still show a part of those names.
- `simulean_types pack=all` fits in one answer again: a row's `module` is left out when it repeats its `pack` (a
  sector pack's presets). A listing too long for one answer is now cut within the limit — it measured its rows as if
  they stood alone and could pass the limit with a note that cut nothing.
- A team member's view no longer allocates when places ask whether it carries an item.
- A tugger train whose tractor drives back the way it came (a stop at the end of its line, the next one behind it)
  turns its train about: its trailers are no longer drawn folded back inside one another.
- A station's `hiddenParts` given as a JSON list (`simulean_set … value=["Roof","Glazing"]`, the documented form) hides
  those parts: the names were stored with their quotes and matched nothing. A list of texts set through `simulean_set`
  now keeps the texts without their quotes (an expression list keeps them), a hidden part goes with every level of
  detail (`Roof` › `Roof_LOD0/1/2`, or flat `Roof_LOD<n>` meshes), and a name that picks no part is a warning listing
  the model's parts.
- Placed models (decoration and kit pieces) can hide parts too: `simulean_place_model … hiddenParts=Roof,Glazing`, or
  `simulean_set object=<placed object> key=hiddenParts value=["Roof"]` later (a *Hidden Model Parts* component, kept in
  the scene and shown in Play; `instead=` keeps it).
- The item frame is documented (architecture §4.8, `Tools/Blender/README.md`): an item model has its leading end — a car
  body's nose — on its local +Z, the way every item view turns it along its travel; EditMode tests hold the library's
  car body, powertrain, front seat, seat rack and body carriers to it.
- The Play view check (`simulean_capture at= check=true`, `until=`, `simulean_model section=view`) counts a tugger
  train's coupled trailers as carried (each coupled to the one before it, not measured from the tractor), finds a part
  fitted to an item that pokes out of the item's body (not its carrier, nor wheels just below the sills), and over a
  span finds an item leaving before one that came in earlier (a paced line: a warning; a Multi Server's parallel slots:
  information). The view's item rows give each item's heading, look (model, material, tint, variant), carrier and
  fitted parts; `section=layout` in Play says why it is refused and what to ask instead.
- An admission condition that reads how many items an element holds (`element.content`, `content('X')`, `free('X')`,
  `stat('X', …)`…) is checked again whenever that element gains or loses an item: a buffer before a Delay that admits
  `element.content < 11` no longer waits for ever after the first eleven. Likewise an admission reading a list
  (`list('L', 'content')`, `count('L', …)`) is checked again on every push and pull of that list. Models whose
  admissions read no content are unchanged.
- A Delay has an optional *Capacity* (items held at once, in their delay or waiting to leave; 0 = no limit, the default):
  a full Delay refuses items and a freed place takes the next one.
- A Walk Grid bakes from the scene's models, not only its colliders (*Source* = *Colliders And Models*, the default of a
  new grid): the library's station models, placed decoration and building-kit walls carry no colliders, so a grid baked
  from colliders left an oven or a booth walkable. Each object without colliders now blocks the cells under its meshes
  between the floor and the obstacle height (a closed body's inside too; a wall's door gap stays open), with the
  clearance around it; floors, floor zones, markings, doors and the team members block nothing, and each element's work
  place, the transport nodes and a location node inside a closed model stay reachable. Saved grids keep their source:
  set *Colliders And Models* and re-bake (*Bake walkable area*, or the grid's `Bake` action).
- A Grid team gets the same automatic points as a Straight one: each element it serves without a location node is
  reached at the place in front of it where a person works, and a team without a home node starts at its own position —
  a scene whose only team walks on a walk grid no longer needs hand-placed location nodes (before, its members did not
  travel to such an element). Elements with a location node and teams with a home node are unchanged.
- A named port of an element (a Paced Line's station input or call-off port, a Separator's or a Pick Face's empties)
  is `Owner.Port` in every path: study and optimiser metrics (`Final Assembly.Seats.input`), KPI display records and HUD
  pins, `stat('Final Assembly.Seats', 'input')` in expressions and chart axes. A misspelt port lists the element's ports.
- The expression function `param('Element', 'key')` reads a parameter of an element as the run was built — the key a
  study varies, as `simulean_params` lists it — so a model KPI can use the line's takt
  (`param('Final Assembly', 'takt.constantValue')`) instead of a number that goes stale when a study varies it. An unknown
  element or key fails when the model is built, naming the closest key.
- `simulean_params fields=stations[3]` lists one item of a list whole (every field by its path) and
  `fields=stations[3].vehicleSocket` one of its fields; a list's own line still cuts its items short, and the answer says
  how to read one whole.
- `simulean_capture` keeps a fitted framing's camera out of walls and machines: when the framing asked for has its
  camera inside an object or the objects hidden behind a wall, it is taken from higher up or with a wider view instead,
  and the answer's `reframed` says why. A framing that works, a shot, a view and a given `distance` are unchanged.

- The Congestion Heat Map paints the busiest tracks of the moment red by default: for the occupancies the 95th
  percentile of the occupied tracks (at least 5 %) instead of a full track, so a robot grid whose tracks are each busy a
  few % of the time shows its hot spots instead of an all-green network; its legend gives the value at the red end and
  *Scale Max* still fixes it.
- The top bar's progress text sits on the progress bar's centre line, right after the whole bar (its track now visible).
- A Separator in Split mode draws each item's copies stacked on that item, by their order within its split: they no
  longer float higher and higher over the run, and once the item has left, the copies still waiting stand stacked on
  its slot, while the item itself is no longer drawn back onto the Separator when the next one arrives. A process team set on an element that takes none (e.g. a Separator) is now
  warned as ignored when the scene is extracted.
- A Separator holding more than one item in Split mode no longer draws the next item inside the copies still waiting
  from the previous one: the item being split is put back on its slot first and its copies always stack on that slot.
- The paint booth and the car-scale paint tunnel models have their roof as a separate part, `Roof` (the paint booth
  also its window panes, `Glazing`): a station shows the item inside to the camera above with the station model's
  *Hidden Parts* = `Roof`, `Glazing` — before, hiding `Glazing` left the booth closed from above. The dip tank's
  pieces have their hood roof as a child `Roof` too (switch it off to look into the hood).
- Kit models no longer ship sockets with a `.001` suffix: the dip tank exit's `Path_1` / `Path_2` (a Delay's path from
  sockets now uses them), the overhead hanger's `BodySocket`, the turntable's and the oven door / window modules'
  `SkidSocket`, the block workspace's `BlockSocket`.
- The building kit's personnel door opens again: its leaf is `Leaf` (it shipped as `Leaf.001`, which the door view
  did not find) and its leaf meshes sit without the stray 90° turn; the kit is re-baked from its script.

- In Play, a click selects a Storage System from any of its cells (also single-load cells on a transport network's
  nodes) and from a load stored in it — its occupancy, put-aways, retrievals and lanes; a second click (or Shift-click)
  on a stored load, or a click on a load out of its lane (a pod on a robot), shows the load itself: where it is, who
  carries it and its labels.
- With *Names* on, clicking an element's name over the model opens its statistics.
- *Customize ▸ Traffic heat map* switches a scene's Congestion Heat Map and its statistic, shown only when the model has
  traffic on a transport network; its legend joins the HUD's legend.
- The HUD's menus no longer overlap: each row reserves its control's height and a segmented control wraps to the menu's
  width at both densities. The top bar shows the time large with the run state and a progress bar beside it, centred on
  one line, and drops labels on narrow windows before anything overlaps.
- A reaction can change an item's 3D model (*Set Item Model*, view only): **Replace** swaps the item's model, **Add
  Inside** shows a library model inside it — centred, resting on its inner floor, fitted inside or scaled, one more
  piece per firing — e.g. a carton added inside an order tote when it enters the take-away conveyor. The model stays
  with the item, so a visual it gets later shows it too; results are unchanged.
- A *Look By Label* follows its label: when a reaction (or anything else) changes the label it reads, the item's look
  changes at once, not only when the item gets its visual.
- A conveyor (a Length-Limited Lane with a speed) no longer lets items overlap at its entry: it takes the next item
  only once the last one has moved its own length + the gap away from the entry (a stop pauses that), and an item
  offered sooner waits upstream. Results of models whose conveyors receive items closer than that spacing change.
- A load's panel lists its stock by SKU and leaves out the SKUs it does not hold (no more −1 rows); a held SKU at 0
  shows 0.
- The HUD's Teams panel opens a team's statistics (busy, free, requests waiting, utilisation, each member's state) and,
  from its ▸, lists its members, each opening its own.
- The HUD's side lists (stations, queues, teams) hold up to 30 rows and scroll with the mouse wheel, with a thin
  scrollbar; *Customize* scrolls when it is taller than the screen.
- Choose the KPI strip's KPIs in Play: the strip's last tile (or *Customize ▸ Its KPIs*) lists every KPI with its
  value, target and status; switch one on or off and drag to reorder (also the tiles on the strip). The choice is the
  HUD's KPI pins, kept with *Keep in the scene*; *Automatic* goes back to the default.
- The HUD's clock is one tidy chip on one line (time, a small run-state badge, the progress bar and its text), *Views* /
  *Customize* are centred, and the element panel starts below the KPI strip.
- HUD presets set every option they own, so going back to Standard restores it exactly (rows included); each preset
  says what it shows. The heat map's key (T) puts its legend straight into the HUD's legend bar.
- A pod is no longer left standing on a track while its robot drives on: a robot about to pick a load up (or stopped
  as a new step began) no longer draws it on itself while another robot still carries it.
- A pod presented at a goods-to-person bay always shows the operator the face the model presents: one arriving
  showing another face (turned at a station facing elsewhere) is turned to it as it is presented, and several face
  steps in one presentation end at the last one.
- A container a robot carries or holds is always drawn on that robot: no place (a queue, a storage lane, a picking
  station's bins or its returns port) positions it meanwhile.
- KPI display records accept every team statistic a study metric reads — the fleet distances (`team:Fleet.distance`,
  `distance_empty`, `empty_trips`…), preemptions and energy (`team:Fleet.charge_avg`, `charging_avg`, `charges`) — and
  a downtime on several targets by each target's name (`downtime:Name@target.repairs`); a tile of a team that does not
  move or charge shows 0 for those, as a study does.
- **AMR goods-to-person warehouse example** (`Assets/Scenes/Showcases/AMR_Warehouse.unity`): 36 shelf-lifting
  robots on a one-way grid with certified deadlock avoidance carry 120 pods between a pod storage field, six picking
  stations (each holding eight open orders on a put wall and calling its pods ahead) and two replenishment stations fed
  from the inbound docks; batteries with chargers, order totes on a take-away conveyor to packing and the outbound
  docks. Its model card gives the parameters worth varying and the KPIs (lines and orders per hour, station
  utilisation, lines per presentation, fleet by state, charge, forced deadlock resolutions); a Recorder tour of nine
  shots shows it with the runtime HUD and the congestion heat map.
- A new reference model, `amr_warehouse`, mirrors the AMR goods-to-person example (grid, pod storage, picking stations
  with a put wall calling their pods, held robots, replenishment, certified traffic avoidance, batteries); its full
  8-hour shift runs on demand (`referencemodels -- --on-demand`).

- A pod no longer ends up askew after a face turn cut short (it left the bay, changed carrier, or no frame saw the
  turn's end — max speed, a paused run captured at any time): its heading is the turn's target from the moment the
  turn starts; only the drawn rotation eases, as a function of simulation time.
- The view check (`simulean_model section=view`, `simulean_capture check=true`) flags a container standing **askew**
  (not square to a station's operator) and one showing the operator **another face** than the model presents; a
  station's row says which face each presented container shows and which the model presents.
- The **Congestion Heat Map** shows in a capture and a take of a shot that switches it on (`views=`): it is drawn at
  once when switched on, and its legend is composited into the picture (an on-screen legend was in neither).
- **A carried container's heading persists** (a robot's team with `loadKeepsHeading`): a pod keeps the heading it
  stood with when lifted, keeps it as the robot turns under it and where it is set down (no more snapping to a cell's
  or queue's rotation), and turns only at a Picking Station's face-turn step — in place, over that step's time, ending
  with the asked face (1-based, of the station's `faces`) towards the operator. Before, every pick-up turned the pod
  90°–360° from its `face` label, anywhere on the route. The team keys `loadFaceLabel` and `loadTurnSeconds` are
  gone (the face and the turn time come from the station). New storage view option **`laneHeading`** (on in the Pod
  Storage Field preset): a unit stands with its cell's heading until lifted, so a scene gives the pods their starting
  headings by turning the cells.
- `simulean_capture` of a Recorder shot (one, or each tile of `shot=all`) shows the shot's `views=` switches, as the
  take does, and puts them back after the picture.
- The building kit's door list says its spacing: doors snap to the walls' 2 m cells and keep a cell apart, so dock
  doors are 6 m apart at the closest; the refusal of closer doors says so.
- **Traffic: a floor no longer jams behind a robot waiting for a charger.** A vehicle whose task holds it idle (it
  waits, where its last task ended, for a charger a vehicle behind it has claimed) is driven past like a free one, and
  one that has not moved since it stood idle stays so until it moves; before, with `assignment = Batch` such a robot
  could stop a whole fleet with nothing counted. New statistic `traffic.wait_max` (where nodes are reserved): the
  longest a vehicle waited for a track or node, a wait under way included — a study metric and KPI path. Results of
  models with reserved nodes whose vehicles wait idle inside a task change.

- Truck: a remodelled generic cab-over **tractor unit** (modelled lamps, grille, mirrors, steps, air and electric coils,
  fifth wheel; wheelbase 3.70 m — the wheel nodes moved, `FifthWheel` did not), and the curtain-sider **trailer's closed
  side no longer renders black**.
- Picking Station from source containers: **`openOrders`** (default 1, unchanged) holds several orders open at once — a
  put wall of order containers: every line of any open order the presented container holds is picked, the next by
  **`openOrderRule`** (`OldestOrder` or `NearestCompletion`), and each order leaves when its last line is picked; calls
  cover the lines of all open orders. The view stands the open order containers on the station model's bins. The
  **Goods-to-Person Picking Station** preset holds 8 open orders. New result of the station:
  **`lines_per_presentation`**.
- Picking Station: **a call no longer waits for a free place at `callTo`** — `callAhead` alone bounds the containers on
  their way and in the approach cells, the ones beyond the cells waiting on their carriers before the first cell — and
  the waiting orders called ahead are their own key, **`callOrdersAhead`** (default 1; they were `callAhead` orders). A
  station also calls again when a container comes back to its storage. Seeded runs of models with `callAhead` change.
- Warehousing presets set up the goods-to-person loop: the **Pod Storage Field** keeps the robot under a pulled pod and
  gives a call the nearest pod (`transportBy.release = WhenItemLeaves`, `scorePulls`), the **Goods-to-Person Picking
  Station** calls its pods (`callAhead = 4`, wire `callFrom` / `callTo` / `waitingOrders`) and lets the order totes leave
  on a plain link (`transportOrders` off), and a new **Pod Approach Cell** (a one-pod Queue keeping its robot) builds
  the approach. The warehouse recipe walks through the wiring.
- `simulean_capture` of a Recorder shot (one, or `shot=all`) draws no connection overlay by default — the shot as the
  take shows it; `connections=` still asks for one — and every capture's answer says what was drawn (`overlay`).
- `simulean_results action=delete` removes the trace / timeline / comparison CSVs a run wrote (`file=`, `timeline=`,
  `compareTo=`, under `Temp/`), as it does exports and captures.
- A model's or an example's card follows its scene: saved or moved, the card names the scene's new path (`scenePath`).
- `simulean_validate` no longer says a team "has no parking" when its members park while idle (`parkWhenIdle`) on
  parking nodes.
- Recorder: a shot can switch optional views for its own duration — `simulean_record_shot shot=… views='Congestion
  Heat Map'` (or `-Name` to hide one) — and they are put back as they were when the shot ends.
- A goods-to-person picking station's source container, held at the bay by its robot, is drawn on that robot at the
  bay node (turning there for its face) instead of on the station's work socket: the pod and its robot no longer stand
  metres apart at the bay or when the pod leaves.
- Studies, experiments and optimisations are counted before anything is enumerated: over 10,000 scenarios or 100,000
  runs (a search: one iteration's candidates, all its runs) they are refused at once with the count, the factors that
  multiply it most and how to reduce it, instead of filling the memory. Raise the limits on purpose: `maxScenarios` /
  `maxRuns` on `simulean_validate`, `simulean_run_headless`, `simulean_run_start` and `simulean_optimize_start`, a study
  file's `MaxScenarios` / `MaxRuns`, the Experimenter's fields or the SimuLean window ▸ Settings. `simulean_validate`
  answers `scenarios` and `runs`; a large study's check builds a covering subset of its scenarios.
- The transport network's capacities are study factors: `network:network.nodeCapacity` / `segmentCapacity`, a node's
  `network:<node>.capacity`, a track's `network:<From>-<To>.capacity`, `length`, `bidirectional`, `type`.
- A structural key (a name, a reference) given as a factor is refused saying so; `simulean_params` and `simulean_types`
  list such keys apart under `structural`.
- `simulean_vocabulary section=statistics` lists every statistic (traffic `idle_passes`; a team's and a member's fleet
  distances and energy; storage and picking counters; every other name under `more`); `detail=full` answers give each
  element the statistics its type reports of its own, each member its fleet and energy, and the traffic block.
- `simulean_hud` in Play answers `live`: each KPI tile's current value, text, target and status.
- **`trafficDeadlocks = Avoid` now avoids.** A vehicle enters a node only when that closes no cycle and the traffic can
  still be scheduled to rest along the routes it knows (a banker's check, in place of the one-step look-ahead). On a
  network with `nodeCapacity = 1`, one-way aisles (two-way only into dead ends) and every team on Avoid, a deadlock
  forms only after an entry that could not be certified: the new statistic `traffic.uncertified_entries` (a study
  metric and KPI path) counts them, `traffic.deadlocks_resolved` what is still forced. Rings, loop stations with held
  vehicles and dead-end stations fed by a convoy run with neither. Results of models that use Avoid change; Avoid
  without reserved nodes now does nothing; a run with Avoid takes about three times the same run with Resolve.
  `simulean_validate` warns about two-way aisles between junctions. `Resolve` (the default) is unchanged.

- `simulean_models action=copy_example` warns when the copy's scene uses copies of the example folder's assets (new
  GUIDs): such a copy is never written back over the example; `action=open example=… maintain=true` edits the example.
- `simulean_remove` removes instances whose prefab asset no longer exists, by their plain name: `missing=true` (those of
  the names given, or all of the scene's), and several objects at once with `objects='A;B'`. `simulean_validate` warns
  about the scene's missing prefabs (name and GUID) and missing scripts.
- **Goods-to-person presets in the Warehousing pack** (Library and `simulean_add_element type=…`), each an existing
  element with its settings: **Shelf Pods** (a source of 24 pods at the start with their stock labels and face),
  **Pod Storage Field** (single-pod cells on their own nodes, delivered to the cell, nearest-cell scores),
  **Goods-to-Person Picking Station** (source containers, 4 faces), **Pod Replenishment Station** (refills the pods'
  stock), **Mobile Robot Fleet** (AGVs on the network with traffic avoidance, loaded speed, turn time, batteries,
  parking, the pod keeping its heading, battery bars) and **Robot Charger** (the charger model on its dock node). A
  preset can carry its own one-line description (`SimuLeanPresetDescription`); `simulean_add_team kind="mobile robot"`
  gives the AGV look. The agents' warehouse topic has the goods-to-person recipe.
- Recorder: **tracking shots** — `simulean_record_shot shot=Chase follow='Robots 3' object=<stand-in> distance=6
  elevation=30` follows a team member (or `follow=item@Element`, an item through the model) from a steady angle.
- A team's member preview while editing stands where the run starts each member: its own home node, else the team's
  next parking node, instead of every member in one row at the team's home node (36 robots made a 50 m row).
- Building kit: `simulean_place_model action=dress kits=building hall=X,Z origin=x,z doors=west:15.3:dock;…` builds a
  hall of a given size and place with the dock and personnel doors listed, instead of fitting it round the model with a
  door per source and exit. A wall or column of the building standing in an element is now a layout-check problem
  (`simulean_model section=layout`), the same sentence the dressing answers.
- Placeholder boxes: `simulean_place_model asset=Box name=… box=L,W,H colour=…` places a coloured box standing in for
  a 3D model not imported yet; `simulean_place_model asset=<model> instead=<name>` later puts the model in the place of
  every placed object of that name, keeping position, turn, parent and name.
- `simulean_place_model action=check asset=<model>` (or `object=<placed object>`): a 3D model read as text — size
  L × W × H, pivot, triangles and renderers per LOD with the LODGroup's heights, materials and their assigned maps, and
  the named sockets with their offsets — so a model's real size is known before it is placed.
- `simulean_capture at= until=` also answers `frames`: the frame rate of Play over the span as text (frames, average
  and worst frame time, the most members and items drawn, the Game view's size).
- `simulean_models action=open example=<name> maintain=true`: an example's maintainer opens the example scene itself
  and `action=save` saves it in place; without `maintain` an example is still only copied, never opened or saved.
- `simulean_remove` / `simulean_move` / `simulean_rename` also take a placed instance of a project prefab (a
  placeholder, a prefab of the scene's own folder), as they take library models and markers; never its asset, a part
  of the instance or an object of another scene.
- Views of a transport network and its loads (view only; results unchanged):
  - **Network Floor Markings** (Library ▸ Visualization): a code sticker per node, a chevron per one-way track, lanes
    tinted by track type or capacity, filtered by node id and track type; batched meshes, never saved in the scene.
  - **Congestion Heat Map** (Library ▸ Visualization): in a run, the tracks coloured green → red by occupancy, waits,
    time waited or vehicles now, with a legend; off by default, key T.
  - A resource team's **Load Keeps Heading**: the carried load keeps its heading while the vehicle turns under it and
    turns to the quarter turns of its `face` label. Vehicles under traffic control with a `turnTime` now rotate on the
    spot over it instead of snapping.
  - A carried load whose model has a `CarrySocket` rests that point on the vehicle's `LoadSocket` (a shelf pod's frame
    on a robot's turntable) instead of its bottom.
- New 3D models for goods-to-person warehouses (Warehousing): a **Shelf Pod** (a mobile fabric-bin rack a robot drives
  under and lifts, full and sparse fill, with a `CarrySocket`) and a **Robot Charger** (a floor charger with a docking
  point and a status lamp).
- Blender asset pipeline (`Tools/Blender`): `--look` checks a model against its spec file (`specs/<Name>.json`: size,
  sockets, triangle budgets) and renders one contact sheet; `--baked` shows the baked textures of every LOD at 5 m
  and 25 m; `--out DIR` sends a test bake anywhere. Bakes now fill the unused atlas texels and keep the albedo
  colour-only, so far LODs and lower texture quality keep the model's colour.
- `simulean_types type=<one type>`: an answer over ~40 KB (a storage type with `detail=full`) comes a page at a time —
  `page.next` gives the next page's arguments (`offset=`) and the pages together hold every key.
- Storage: **lane scores** — `locationPolicy = Score` with `placementScore`, an expression per candidate lane (the
  highest wins) over the load and the lane: `lane.distance` (from the load's arrival point, along the network),
  `lane['to:NODE']`, `lane.free`, `lane.count`, `top.<label>` (the load at the lane's face); an ABC slotting is such a
  score. `retrievalScore` chooses among the matching loads of a programmatic retrieval (e.g. the one nearest the
  requesting station). **Several I/O points** (`ioNodes[i]`: `node`, `side`; a load's `side` label picks its point).
  **`deliverToLane`**: carriers drive straight to the lane chosen when they set off and collect retrieved loads there —
  a lane of capacity 1 on its own node is a single-load cell (shelf pods on an AMR floor). With the defaults nothing
  changes (every seeded result is the same).
- Picking Station: its **stock and returns ports are carried ends** — they stand at the station's location, so robots
  deliver source containers into the stock port, and the returns go back on the station's `transportBy` (before: a plain
  link). A robot kept under its pod (`transportBy.release = WhenItemLeaves`) stays under it at the bay while it is picked
  and carries it back. New key `transportOrders` (default on): off, the order containers leave by a plain link while the
  team carries only the returns. Models without a transport on the station are unchanged.
- The traffic's statistics are **study metrics and KPI tiles**: `traffic.waits`, `traffic.wait_total`,
  `traffic.deadlocks_resolved`, `traffic.idle_passes` (e.g. a KPI display record `traffic.deadlocks_resolved: target=0
  better=lower`); before they were only in the exports. In the Optimizer's inspector: metric scope *Traffic*.
- A list puller's **`pullsInTransit`** (default 1, unchanged): how many of its pulls may be under way at once (matched,
  the item still on its carrier or being retrieved), so a station fed from a list by carriers is not starved while one pull
  travels. Each one needs a free place.
- Picking Station: **calls the source containers its lines need** — `callAhead` (0 = off, unchanged), `callFrom` (the
  storage's stock list), `callTo` (the first approach cell) and `waitingOrders` (the order queue in front): for the first
  line no container present or called holds, it calls the container holding that SKU that the storage's `retrievalScore`
  ranks best from the approach cell (ties: the other waiting lines it serves), up to `callAhead` on their way or queued.
- Storage **`scorePulls`**: a pull of the published stock takes, among the loads the puller's query matches, the one with
  the best `retrievalScore` from the puller's location (the pod nearest the requesting station); ties keep the list's
  order. Off by default: the list's order chooses, as before.
- Picking Station: **source containers** (`sourceContainers`, goods-to-person). The stock input receives containers —
  shelf pods, source totes — holding several SKUs on their labels `stock_<SKU>`; each order line takes n pieces from a
  container present, turning it first to the line's face (`face_<SKU>`, `faceTurnTime` per step, `faceTurnBaseTime`;
  the container's `face` label follows, for views), then `lineTime`. A container goes back by the returns output once no
  line of the current or the waiting order needs it, so one presentation serves several lines. Off by default: nothing
  changes.
- New results: a storage's `putaways`, `retrievals` and `occupancy` (time-weighted content over its capacity), beside
  its `relocations`; a picking station with source containers: `picks`, `pick_lines`, `source_containers`,
  `face_turns`. All restart at the warm-up.
- **Batteries on any team member** — a team's `energy` group: capacity, initial charge, use per distance (empty / loaded)
  and per hour (idle / busy), charge rate, chargers (one member each). A member under `chargeBelow` after a task drives to
  the nearest free charger (or waits in line) and charges to `chargeTo`; a free member under `opportunityBelow` charges
  while staying available and yields to any request once above `releaseAbove`. Charging is the member state `CHARGING`
  (not utilisation). **`parkWhenIdle`** on a team with parking nodes: a freed member drives to the nearest free one and
  stays available on the way. A team without them runs as before. In a scene: the team's *Park When Idle* and *Use
  Energy* (chargers are transport nodes), and *Show Batteries* — a battery bar over each member and the lamp of a charger
  model lit while a member charges there. New
  results: a member's `charge_avg`, `charge_min` (fractions of the capacity), `charges`, `energy_used`; a team's
  `charge_avg`, `charging_avg` (members charging at once on average) and `charges`.
- Traffic on the network — node reservation, deadlock avoidance, track statistics. With the defaults nothing changes
  (every seeded result is the same).
  - **Node capacity** (the network's `nodeCapacity`, Unity *Node Capacity*; a node's own `capacity`): with 1 or more a
    vehicle holds the node it stands on — idle, parked and working members too — and takes the next track and the node
    at its end together. Idle vehicles standing on a route are driven past and counted (`traffic.idle_passes`).
  - **A track's own capacity** (`capacity` on a track; 0 = the network's segment capacity).
  - **`trafficDeadlocks = Avoid`** on a team (default `Resolve`): a vehicle looks ahead and waits before the entry that
    would close a deadlock. It keeps a one-way grid with spurs and loop stations free of forced resolutions at a
    moderate number of vehicles; what it cannot avoid is still resolved and counted (`traffic.deadlocks_resolved`).
  - **`speedLoaded`** (the speed with something on board; network, matrix, straight and grid travel) and **`turnTime`**
    (time per 90° of heading change at a node, under traffic control) on a team.
  - A **`segments`** table in the results (and the *Segments* sheet): each track's traversals, waits, time waited and
    mean occupancy.
  - Traffic costs about a third less time per run than before (a route's tracks are resolved once).
- **Fleet allocation:** a team's `assignment` says who chooses — `TaskFirst` (default, unchanged), `ResourceFirst` (each
  freed member takes the best request; the new request field `distance` is measured from it, so `requestOrder =
  |distance` is the nearest task first) or `Batch` (free members and waiting single-member requests matched at once with
  the least total distance, by the engine's own Hungarian solver; `batchPeriod` collects requests between matchings). A
  new choice-rule site, `IAssignmentRule` (`assignmentRule`, `simulean_rule_new kind=assignment`), scores each request ×
  member pair instead. New results for the members of a moving team and the team's sums: `distance`, `distance_loaded`,
  `distance_empty`, `empty_trips`.
- **A carrier that stays with its load:** `transportBy.release = WhenItemLeaves` (Unity: *Release* in the Transport
  block; default `AtDelivery`, unchanged). A carrier that delivers to an element which carries its items on with the same
  team stays under the load, HELD and unavailable, while the item is there — queue cells, a station working on it — and
  carries it on itself: one request and one task per visit instead of one per leg, no empty trip in between. With node
  reservation it stands on the node of the place its load is in and moves with it. Released when the item reaches an
  element that does not carry it on with that team, or leaves by another way. The time under the loads is the members'
  `state:HELD`; `ResourceDispatcher.Holds` tells which member holds which item, for views.
- A Storage System's `transportBy.release = WhenItemLeaves` (Unity: *Release* now shown on a storage's Transport
  block) keeps the carrier of a retrieval pulled from its published stock under the load in a pulling element that
  carries it on with the same team, as a direct transport does: a pod's visit storage → queue cells → station → storage
  is one request. Default `AtDelivery`: nothing changes.
- A member kept under its load in a place (`transportBy.release = WhenItemLeaves`) is drawn under that load at the queue
  cell or station — the load standing where the place draws it — instead of the load jumping onto the member at the node; the
  member's view key `heldLift` (`Lowered` default, or `Raised`: the load kept on the lifted table).
- Fixed: an empty container a Separator sent on through its next elements was drawn back on the separator's slot (two
  containers on one queue cell); empty containers waiting at a full empties port now stand past the separator's slots.
- Fixed: the mouse wheel zoomed a hundred-and-twentieth of a step per notch in Windows players (the camera divided an
  already scaled reading by 120). A pen or a touch screen now points, selects and pans as the mouse does.
- Recorder takes show the **runtime HUD** (Presentation by default): KPI tiles, legend, the shot's title band, the clock
  and the SimuLean icon, composited on the GPU and refreshed on the video's own clock. Per shot (`simulean_record_shot`
  `hud`, `kpis`, `charts`, `focus`): a preset or none, the KPIs shown first, trend charts, the elements the shot is
  about; a name that does not resolve refuses the take. Optional **end card** (`endCardSeconds`): the wordmark, a
  title and the headline KPIs.
- HUD **model kinds** (Auto, Basic, Manufacturing, Logistics, Service): the panels are laid out for the model and the
  likely bottleneck is marked only where it means something (switchable). Clicking an operator, a vehicle or a crane
  shows its stats in the drawer. New agent command **`simulean_hud`**: preset, kind, panels, pins, KPI display records,
  theme — and what the HUD will show, with the names it cannot resolve.
- HUD **state dots** over the stations (or every element), the selection, the likely bottleneck and the element of the
  row under the mouse ringed in the view; element labels and Recorder captions gain `{kpi:…}`, `{metric:…}`,
  `{state}`, `{util}`, `{content}`, `{output}`, `{wip}` from the HUD's last capture.
- HUD **Data** tab: the model's data tables with their origin, size, when they were read and which elements read them —
  with a check that each finds the columns it needs —, a preview of each as the run read it, *Export as read*, *Open
  origin*, one result table at a time with its own export, and the run's results exported to CSV, JSON or Excel.
- HUD **charts strip**: the scene's dashboard charts as cards along the bottom, paged when they do not fit (the
  dashboard's old window, its corner and columns settings are gone). *Customize ▸ Keep in the scene* keeps the HUD
  settings changed in Play.
- HUD: **teams** (members by state, utilisation, requests waiting) and **downtime** (stops in progress, the machines
  stopped longest) panels; the **selection drawer** — click an element to see its KPIs, charts and detail on the right,
  pin it or frame it — replaces the old inspector window (scenes keep their settings and contributors); the *Analyst*
  preset; the icon instead of the wordmark on narrow screens.
- HUD **Run settings** (click the clock): a speed slider, the run length in calendar time or in s / min / h / d, the
  warm-up; and a **headless run** from the HUD — the model runs to the end without the 3D view, the panels show its
  results, *Export (Excel)*, *Back to live*.
- **New runtime HUD** (UI Toolkit, replaces the old one in every scene with no change needed): a top bar with the
  SimuLean logo, run state, clock, run and speed controls, seed, views and help; KPI tiles with target status and
  trend; the stations ranked by how much they constrain the flow with the likely bottleneck marked and explained;
  queues fullest first; the state legend. *Customize* switches the preset (Standard, Minimal), dark / light theme,
  density and each panel. It scales with the screen and shows in player builds.
- **KPI display records** (the clock's *KPI Display*, config `KpiDisplay`): label, unit, format, target, warning
  threshold, which way is better, trend and where a KPI shows (`oee: label=OEE format=P1 target=0.85 warn=0.75`); a
  record may name any metric path (`Exit.output`, `team:Ops.utilization`). Checked when the model is built.
- Time series now include the model's KPIs (`kpi:name`), so a KPI can be charted over time.
- The engine computes the live interface's view model (`LiveSummary`): KPI tiles with status and trend, stations ranked
  by how much they constrain the flow with the likely bottleneck marked, queues fullest first, teams, stops in progress;
  and its design tokens (`UiTokens`: dark and light themes from the SimuLean brand, state colours, spacing, type).
- New car body: a generic late-1970s compact hatchback with modelled lamps, bumpers and a pressed hatch, period steel
  wheels; its bare-metal and primer states show no lamps or bumpers (not fitted yet). The dip tank's bath reads as
  liquid and the bodies dive fully under it; the car-carrier truck has a coloured cab.
- People move more naturally: standing people shift their weight, look round and sway, each at their own pace; the
  walk has its bob and hip turn; operators at a car on a line lean in and reach (a new `Assemble` clip).
- Paced line view: a vehicle entering while the line moves rides in with it instead of appearing on the one leaving,
  and a vehicle coming down from a raised section keeps its hanger until it is down.
- The pipeline renders soft shadows (4096, 220 m); a concrete floor takes a tint (`SimuLeanFloor.concreteTint`).
- **Showcase Look** tool: post-processing, anti-aliasing, ambient occlusion, ambient light, reflections and an outside
  ground for demos and videos (captures and recordings too); a scene without it is unchanged.
- **Item carriers:** an element can mount what its items ride on (a skid, a skillet, a hanger) — it travels with the
  item until another element changes it. View only.
- Scenes with a building or crane kit are much smaller: the kit's generated pieces are rebuilt when the scene opens
  instead of being saved in it.
- `simulean_move rotY=` turns an element, team, tool or decoration (in place, or as it moves).
- New 3D models for car plants and line supply: dip tank, curing oven and high-bay body store kits; skillet, overhead
  hanger with its rail and a lift assist; line-side flow racks, a kit cart, high-bay lamps and cable trays; a car-carrier
  truck; a roll-frame trailer for the tugger train; an oven module with inspection windows and a lit inside.
- Paced-line view sections (a carrier and a height from a position on: skillets, raised hangers) and a resequencing
  bank shown on a store's compartments (`slotsRoot`).
- Agent commands: an object field takes a library model by name, `simulean_apply` moves turn (`rotY`) and refuse unknown
  keys, `place_model along=z` rows, hanging lamps are not reported as floating, an element's footprint leaves out the
  decoration under it, a recording can start at a model time; the visibility check sees through open racks and frames
  (rays tested on the meshes), a resequencing bank's items in its store's slots are not reported outside it, and
  removing decoration names the shots and fields that pointed at it; the views' check knows hung items, a store's upper
  compartments and a line's operators at their posts.
- A concrete floor surface (`SimuLeanFloor.surface`), floor zones painted as a line with a hanging sign, and vehicles
  that turn smoothly through the corners of a paced line's path.
- **Item look variants:** Set Item Look's value names a material of the item's model (`'Primer'`, or `item.colour` by a
  label), listed in the new **Item Materials** tool — a car body in white, primed and painted without prefabs per state.
- **KPIs on screen:** the runtime HUD shows the model's KPIs live (top right); a KPI named `_x` stays a hidden helper.
- A Delay can give the items that enter a look (**Item Look**): an order becomes the part it stands for.
- Paced-line operators walk to their own station (beside its pitch), not all to one point of the line.
- Member homes and parking nodes now work for straight-travel teams too (they were ignored).
- Agent commands: `simulean_place_model asset=Marker` places an empty named point (a line's path waypoint, an item
  position); move / remove / rename take placed library models and markers, and `Name#2` picks one of several of a name;
  the dressed hall can leave out its roof beams (`roofBeams=false`); a capture with `connections=none` is clean (no marker
  discs); a floor zone is rebuilt when set; the view check reads a queue's / delay's grid area.
- Agent commands: setting a station's look (`custom`, `selected`, `modelYaw`, `hiddenParts`) rebuilds its model at once
  and adds the station model to an element without one; **`hiddenParts`** hides parts of a model (kept when rebuilt); an
  object field can name a part of the element's own model (`inItemPosition = ExitSocket`); a model placed under a
  scaled parent keeps its own size.
- **Model KPIs**: the clock's *Model KPIs* (`kpis`) define the model's own indicators as `name = expression` over the
  run's statistics and the KPIs before them (an OEE: availability, performance, quality); reported as
  `model.kpi:name` and read by the dashboard, studies and exports.
- **Resequencing Bank** (Manufacturing): parallel lanes that restore a planned sequence and keep colour blocks together
  — a selectivity bank; `released_in_sequence`, `out_of_sequence`, `sequence_adherence`, `group_runs`, `group_run_avg`.
- Paced line stations can **work** on each vehicle with **operators** of a team (`workTime`, `operators`, `crew`; a
  work-only station switches off *Fits Parts*): the line waits for the work — `work_stops`, `work_stop_time`.
- 95th percentiles: a Queue's `stay_p95`, a Sink's `tis_p95` and every item statistic's `p95`
  (`Element.tally:name:p95`). A storage system reports its `relocations` (blockers re-homed to reach a load).
- The warm-up now restarts the traffic counters (`waits`, `wait_total`, `deadlocks_resolved`) and the counters of the
  storage system, pick face, base-stock replenisher, call-off point and a paced line's call-off orders; they included
  the warm-up period (a traffic wait under way at the warm-up counts from it). Results of
  models with a warm-up and one of these change accordingly.
- Fleets spread out: a team member can have its own home node (`members[i].homeNode`), and a network team shares
  parking nodes (`parkingNodes`) — members start on them and, with *Return Home*, go after each task to the nearest
  free one. `simulean_validate` warns when vehicles under traffic control start stacked on one node, and
  `simulean_model` shows the members' homes and the parking nodes.
- Faster large networks and conveyors: routes come from one shortest-path search per origin (the same routes), traffic
  no longer builds text keys per step, a conveyor's exit and view read one lane at a time, and a vehicle measures its
  load once. A 20 × 12 grid with 20–80 vehicles runs 1.7–3.3× faster.
- A team's member order can name one of its named orders (*Resource Order Name*, `resourceOrder`), so a study compares
  member orders — nearest (`|distance`) against longest idle — as it does request orders.
- An inter-arrival Source brings several items per arrival (`itemsPerArrival`, default 1): a blocked source holds the
  batch, a lost arrival loses it whole. One `simulean_apply` can change a rack's layout and set its lanes; the types of
  a preset give the fields of the type it places; `simulean_card append=true` adds to a field's text;
  `simulean_results action=read compareTo=` compares a set after the run; a full answer gives each element the KPIs of
  its type (no utilisation for a sink or a queue). A result set saved in the project database keeps the model's
  warnings of each run.
- `simulean_capture at=` checks the moment against the clock of the active scene; with another scene open it could take
  that scene's clock, accept a time past the run's end and enter Play. `simulean_test_status` answers `aborted` when
  Unity's Test Runner stops mid-run (it stayed `running`).
- Clearer answers: metrics joined by `,` say to separate them with `;` (they failed as an unknown statistic); a factor on
  a reaction that only changes the items' look says identical results are expected (not "the factor may not bind"); the
  Queue capacity note says 100 is the default value, needing nothing when set on purpose; `simulean_diagnose` types a
  queue `Queue`, as the other commands; `simulean_apply` gives an added team's member names.
- A Multi-Server now draws an item waiting for its operator (or its setup) in its slot at the station; it stayed where
  it came from — at the buffer or the source — until the operator arrived.
- Checking what the run's views show without reading pictures: `simulean_model section=view` (in Play, also paused)
  answers per element the items it holds against those drawn, where they stand and how high they pile, per team each
  member's place, way and load, and the problems — items not drawn, outside their station, floating or inside each
  other, a pile far above its station, a member off its way or inside a machine, a load away from its carrier;
  `simulean_capture at=<model time or date>` enters Play, drives the run to that moment and renders the picture there
  (or with `check=true` answers that check), and with `until=` / `every=` checks the views over a span and says when
  each problem was first seen — a job read with `simulean_capture wait=50`, stopped with `cancel=true`.
- Presenting a model takes fewer retries: a camera view keeps the objects it frames, so `simulean_view` given only new
  angles frames them again (it turned about a pivot fitted for the old angle); `simulean_capture view=<name>` takes the
  picture from a camera view, `objects=` with `shot=` / `view=` checks those objects from that framing and
  `objects=all` checks every element; the `at=` answer names the model's time unit, and the framed line counts each
  team's members. `simulean_record_shot`: with `replace=true` a record naming an existing shot keeps its other fields;
  a non-zero `orbit=` with an object makes an orbit shot; listing with no Recorder answers an empty list; every answer gives the
  output format (and `simulean_record_start` warns before Play when it writes only frames) and an edit says whether the
  captions' placeholders resolve. The speed check measures a glide out to an overview against the overview (a glide in still
  against its own framing) and its warnings give the seconds needed. `auto=tour` follows the material flow — feeders shown where they feed, returns and
  empties with the area nearest them, each area captioned by its main element or role, no tiny target shot alone.
  `simulean_run_headless metrics=output:Sink` answers the form meant (`Sink_output=Sink.output`). A shot frames
  several objects (`objects='A;B'`, or `objects=all` for the whole model; looking at their middle, the distance fitted to all of them); `fit=true` lengthens
  every glide and orbit that is too fast in one call; reframing the view the reset view stands at moves the reset view
  with it.

- Dressing a scene in one call: `simulean_place_model action=dress` fits the floor to the model, builds an industrial
  hall round it with the building kit (doors at the sources and exits, `height=`), stands an overhead crane's runway on
  columns when nothing carries it, marks the areas and the walkway, and places the library packs' decoration by role (a
  supply pallet per manual station of a manufacturing scene, aisle rails along a rack, waiting seats behind a queue of
  patients — each pack's decoration only for the elements of its sector); `kits=`, `margin=`, `objects=`,
  `preview=true`, `clear=true`. What it makes is tagged as generated: dressing again keeps what is as planned and
  follows a re-layout, clearing never touches objects placed by hand. The layout check also reports decorations
  standing in each other and crane runways with no column under them.
- The *Building ▸ Workshop* preset's crane now runs on the hall's column brackets only (it also stood on columns of its
  own, two columns at each bracket); the hall is built by the same builder as a dressed scene's, with the same layout.
- Presenting a model without reading pictures: `simulean_view` sets the scene camera's views (keys 1–9, the reset
  view) framed like a capture; `simulean_capture` is 960 × 540 by default, takes `size=thumb|small|full`, makes one
  contact sheet of every shot (`shot=all`) and answers a framing's problems as text without rendering (`check=true`:
  a target out of the frame or hidden, a camera under the floor or inside an object); `simulean_record_shot` takes a
  whole shot list in one call (`shots=[…]`, `replace=true`), writes an automatic tour (`auto=tour`) and checks every
  shot (also speed and caption placeholders); `simulean_record_start` refuses a take with a blocking shot problem
  unless `force=true`. Agents read these in the on-demand topic `docs/agents/topics/present.md`.
- Recording a video is cheaper: the frames are read back from the GPU without stalling it, captions are burnt in place,
  the Recorder's anti-aliasing is a setting (`antiAliasing`, default 4), and each take reports its milliseconds per
  frame (`timing.csv`, `simulean_record_status`).
- The layout as text: `simulean_model section=layout` answers a summary and the layout's problems — overlapping
  footprints (turned with their objects), floating objects, objects off the floor or outside the building, flow running
  against +X, a flow line crossing an element, decoration inside an element, gaps narrower than an aisle (`aisle=`) —
  and, when asked (`fields=`, `objects=`, `detail=full`), where each object stands (place, turn, footprint, 3D model,
  stage along the flow). `simulean_validate` and `simulean_move` report overlaps of turned footprints the same way.
- The layout by parameters: `simulean_move action=arrange` lays out the model from its flow in one undoable call
  (stages along +X, branches in rows, aisles between footprints, teams in front of the stations they serve, lists
  behind; `style=line|u|grid`, `origin`, `objects`, `keep`, `rotate`, `preview=true`) and answers each move and the
  problems left; `simulean_move`, `simulean_apply`'s `move` and `simulean_place_model` place an object beside another
  (`near= side= gap= align=`, in that object's own frame, an aisle of 1 m by default), and `simulean_place_model
  count= step=` places a row of copies in one call.

- The test gate runs on Windows, macOS and Linux (Windows PowerShell or PowerShell 7) and CI runs the standalone suites
  on the three systems; [CONTRIBUTING.md](CONTRIBUTING.md) explains how to propose a change.
- A capture without a graphics device (a batch run with `-nographics`) refuses with a clear message.
- `simulean_run_headless`, `simulean_run_start` and `simulean_optimize_start` write the runs' state timeline
  (`timeline=<csv>`: every element's and resource's states over time) and job trace (`file=<csv>`: every item's stay in
  each element) to files; the answer gives the files and their row counts.
- Expressions get `worktime(a, b)`: an element's working time between two instants, from its shifts — a replay holds
  a job or anchors its end in calendar time while the shift pauses the work.
- A history comparison matches a job done at another parallel station (`Weld 2` for `Weld 1`) and counts it in
  `same_station`, counts the jobs that went through in no time (`untimed`) and no longer gives a crew to a station
  without a team; `utilization_onshift` is a metric of every element (its utilisation when it has no shift).
- `simulean_models action=neutral` opens the neutral scene; `simulean_load_table` on a missing object says how to add a
  data table of its own.
- `simulean_run_headless` / `simulean_run_start` take `compare=<csv>`: each scenario's run is compared with a recorded
  history (start / end errors, same station, crew overlap, order, progress), the per-job table written to a file.
- A shift takes dated extra windows (`extraWindows`: `2026-11-14 06:00-14:00` for a Saturday, `22:00-24:00` for
  overtime) on top of its weekly pattern, also on a holiday.
- The agent guide has a topic for replaying a recorded history through a model and forecasting from now
  ([docs/agents/topics/history.md](docs/agents/topics/history.md)): the data to prepare and the factors that force each
  job's end, earliest start, station and crew.
- A station's job can name its crew: `processBy.crew` (Resources ▸ Process *Crew*) is an expression giving the names of
  the members who do the job, separated by `;` (from a label or a data table). The job then takes exactly those members,
  however many the requirements ask; empty keeps the requirements.
- A study can turn a distribution into a formula: its type `Expression` and the formula are factors
  (`Station.setup.time.strategyType = Expression`, `Station.setup.time.expression = …`). A setup without a crew whose time
  is `max(0, <date> - now())` holds a job until that date. The catalog lists an Expression distribution's formula as text.
- SimuLean is archived on Zenodo with each release: [doi:10.5281/zenodo.24460337](https://doi.org/10.5281/zenodo.24460337)
  (all versions).

</details>

## 1.3.0 — 2026-11-20

The agent interface after evaluation rounds with AI agents building models from written briefs, and a cleaner code base.

**Agent interface**
- Compact answers with pages for long studies; vocabulary sections in `simulean_vocabulary`; field tooltips in
  `simulean_types` / `simulean_params` on request; the model's own warnings in run and study answers.
- New commands and operations: `simulean_move` (and the `move` operation of `simulean_apply`), `simulean_results
  action=delete` for what the commands wrote; `simulean_set value=""` clears a field.
- Studies: paired scenario comparison (`compareTo`), min / max over replications, derived metrics that read the
  factors, a downtime's enabled switch and declared text settings as study factors; an incomplete scenario's error
  gives the model's values; `simulean_validate` takes horizon, replications and seed.
- `simulean_model` names the teams, shows a timetable's rows, every downtime in the logic, and each team's and
  downtime's metric paths; `simulean_capture` frames the model with its nodes and teams and draws the connections.
- Clearer errors and notes: errors name the team path or the Multi-Server, notes on metrics, factor levels and full
  buffers at a deadlock, circular waits, default capacities, distributions echoed as set.

**Engine**
- Sources: a rate per period (non-stationary Poisson arrivals from a rate table).
- Statistics: a Sink's time in system (`tis_*`), a Queue's `stay_p90`, user properties as metrics (`property:NAME`),
  `downtime_total` (time stopped) next to `downtime_scheduled`.
- Downtime: an *After Current* stop waits for the work in hand instead of cutting it; a new downtime takes its kind's
  state and mode (a shift: `OFF_SHIFT`, *After Current*).
- Resources: requirement-only resource uses; a use's team is its switch and its default team.
- Fixes: carriers waiting at a puller deliver once each when it resumes; a downtime's pooled repair wait is weighted by
  the crews that arrived; logic priorities, skipped outputs and the BLOCKED reason reported right.

**Unity**
- Team placement and overlaps, the crane team's edit-mode preview as in the run, every resource use drawn in captures.

**Project**
- Opening the project needs no git: the unused *MCP for Unity* package (a git dependency) was removed; every
  package comes from Unity's registry.
- Prebuilt runners for Windows, macOS (Apple silicon) and Linux attached to the release: the editor downloads the one of
  its machine on first use, so studies run outside the editor without installing .NET (SimuLean window ▸ Settings ▸
  *Download the runner*).
- A clean first open: physics settings upgraded, the deprecated VS Code package removed, no serialization warnings.
- The Universal Render Pipeline (URP 17.6) replaces the deprecated built-in one: every material converted to URP Lit,
  the model importer makes URP materials, the connection overlay draws after each camera.
- The Input System package replaces the deprecated Input Manager for the camera, HUD and run-time panels.
- The hall crane's runways stand on steel columns of the building kit, kept clear of every work station and its floor zone.
- The shipyard example: a hall of two bays with a bridge crane each (the sub-assembly and the turning bay), the
  goliath crane parked clear of the level-luffing crane.

**Code and tests**
- The engine's model build in named passes, namespace cycles removed, duplicated helpers merged; the Unity commands edit
  through one edit session; extraction rules testable without the editor.
- The standalone test suites on GitHub Actions (Windows, .NET 10); a lint for comments that should say why, not when.
- Documentation for agents as a core guide plus topic modules (resources, warehouse, logic, setup and data); the paper
  linked in the README and `CITATION.cff`.

## 1.2.0 — 2026-11-09 (milestone, in 1.3.0)

Resources, setups and operating logic.

**Resources**
- Preemption on everything that uses resources (modes None, Resume, Restart, Abort); a resource's breakdown hands its
  work over.
- Repair crews: a downtime repaired by members of a team (`WAITING_FOR_REPAIR`); a team as a downtime's target.
- Resources from several teams, all at once or in order; reserving room downstream before a job; securing the process
  resources before the part enters (Multi-Server).
- Max-wait timers on resource requests, queue items and list pulls (Give Up, Reroute, the *Wait Timed Out* signal).
- Team `state:X` shares in results, series and study metrics; stop a run when there is no progress.

**Setups**
- Setup / changeover times on the Multi-Server, the Combiner and the Picking Station; a setup matrix; grouping by setup.

**Operating logic**
- Typed settings for every element (one settings class per type), the parameter catalog built from them.
- Best-score routing, a Queue's offer order, expressions in list queries and orders, a team's named request orders,
  the admission wake-up and the *Retry* action, the Token Pool preset, the *Set Item Look* action.
- The logic viewer (*Tools ▸ SimuLean ▸ Model Logic*, `simulean_model section=logic`) and choice rules written in C#
  (`simulean_rule_*`), with rule warnings in `simulean_validate`.
- One expression language everywhere: contexts, `origin.` / `destination.`, `stat` / `team` / `list` / `count`,
  `has(x)` and `??`, `ln`, `exp`, `clamp`, `triangular`, `lognormal`; expressions checked as they are entered and at
  build (unknown names, NaN, text arithmetic).
- A stopped source holds, pauses or loses its arrivals.

**Examples**
- `Workshop_Resources`, `Setup_Changeover`, `Workshop_Advanced`, `ChoiceLogicDemo`; a model card and a result check for
  every example. `CombinerScene` and the old resource example scenes were removed.

**Breaking changes**
- Catalog and config keys are the settings' field paths (e.g. `processBy.priority`, `tasks[i].duration`); item labels
  are `name = expression` records. Scenes made with an earlier version are migrated when the project is updated; keys in your own
  scripts or study files must be renamed.
- Public names in US spelling (states `TRAVELING`, …) and clearer names: `offerOrder` / `offerScan`, `gated`,
  `arrivalsOnStop`, `jobOnMemberStop`.
- Exchange format 2 (typed settings): a model or study file written by an earlier version must be exported again.

## 1.1.0 — 2026-11-04 (milestone, in 1.3.0)

Studies outside the editor, the Warehousing pack and the model frame.

**Studies outside the editor**
- The runner `simulean` (`Tools/Runner`, .NET 10): studies and optimisations from the editor run in a separate process
  with identical results, about 10–25× faster on long runs; self-contained builds for Windows, macOS and Linux.
- The model as JSON without Unity (exact round trip), the study as data, whole result sets as JSON.

**Warehousing and line supply**
- A storage's stock as a model list, named ports and element metrics; pick faces and a base-stock replenisher; milk
  runs (tugger trains, rail shuttles); call-off points, a paced line and a sequencing station; procedural racks, floor
  markings and signs; the `Warehouse_ToLine` example.
- The Separator (the Combiner's inverse; a Line-Side Unpacker in the Manufacturing pack) and the Combiner's assembly
  view: components travel onto the main item, packing on load, Palletizer and Tote Packer presets.
- Storage with physical dimensions, put-away by a transport team, pass-through after a minimum dwell time.

**Modelling environment**
- Modelling in the Scene view (Place tool, the SimuLean bar), a 100 × 100 m floor in new scenes, a click on an
  element's part selects the element.
- The model frame: every element view flows along +X and faces −Z; scenes and prefabs migrated.
- Model management: a models folder, model cards, the Models tab, `simulean_models` / `simulean_card`.
- Library entries folded in families with rendered icons; new 3D models (AS/RS stacker crane, turning rollers,
  inspection reject pusher, unpacking and picking stations, hospital furniture); resource teams visible by default.
- Fixes: a queue is BLOCKED while none of its items can leave, a conveying speed for
  length-limited lanes, a team option to return home after each task, downtime totals during a running stop.

**Breaking changes**
- The Unpacker is replaced by the Separator; the Gate Queue is the Queue's *Release on command*.
- Every random use of an element draws from its own stream: seeded results differ from 1.0.

## 1.0.0 — 2026-10-22

First public release.
