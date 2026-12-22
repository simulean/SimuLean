# Topic: resources — teams, priorities, preemption, downtimes

Read after the core ([workflow.md](../workflow.md)) when the model has operators, vehicles, cranes, shifts, failures or
repair crews. Every recipe gives the exact keys; `simulean_types type=…` adds the fields' `help` notes.

## A team and who uses it

```json
[{"op": "add_team", "name": "Operators", "members": 2, "kind": "operator"},
 {"op": "set", "object": "CNC_A", "key": "processBy.team", "value": "Operators"},
 {"op": "set", "object": "Rack", "key": "transportBy.team", "value": "Forklifts"}]
```

- **`kind`** gives the members that kind's 3D model and realistic speed (sets `speed` and `units = Physical`, m/s):
  operator, doctor, nurse, fitter, welder, painter, outfitter 1.2; bed / stretcher / wheelchair porter, pallet truck, agv,
  hall crane, level luffing crane 1.0; forklift 2.5; tugger, stacker crane 2.0; robot (vacuum, welding) 1.5; spmt 0.8;
  goliath crane 0.6; welding gantry 0.5 (plurals and aliases accepted; an unknown kind gets a did-you-mean). **Setters,
  mechanics, technicians:** `kind = operator`. **A kind is a preset over the team component's defaults:** it sets only
  the members' 3D model, `speed` (the kind's m/s) and `units = Physical` (a robot also gets its arm cell); every other
  field keeps the component default. **The component default** (what a team gets with no kind and a name that is not a
  kind) is `speed = 1` in `units = Model` (1 distance unit per model time unit: 1 m/min in a minutes model, 1 m/h in an
  hours model — far too slow for people or vehicles). So `kind = operator` gives 1.2 m/s, no kind 1 unit per time unit.
  A name that is a kind (`Forklifts`, `AGVs`) applies that kind. The `add_team` answer says which it applied: `speed`,
  `units` and `speedFrom` (the kind, the name, or the default).
- **The speed fields** of a team: `speed` and `units` (`Physical` = m/s, converted by the clock's time unit; `Model`);
  `simulean_set object=Forklifts key=speed value=1.5`. A repair crew is a team like any other: its `speed` too.
- **Travel** (`travel` of the team): `Straight` (the default: straight lines between the elements, a move takes
  distance ÷ speed), `Abstract` (no travel), `Network` (on the tracks between Transport Nodes), `Matrix`, `Grid`, `Axes`.
  **A team with no `travel` given walks:** each job then includes the walk from where the member stands, and the walk
  counts as busy. A setter or repair crew whose walk the system does not describe needs `travel = Abstract`; the team's
  `simulean_model` block shows the travel it got.
- **Cranes on one rail (`rail.*`, Axes or Straight travel):** `rail.axis` (X / Y / Z), `rail.gap` (the smallest distance
  between two neighbours' positions), optional ends `rail.from` / `rail.to`, and per member `members[i].zoneFrom` /
  `zoneTo`. The members never pass or come closer than the gap: a move waits for the stretch it sweeps (state
  `ZONE_WAIT`, busy), a free neighbour in the way drives aside, the oldest waiting move goes first. With
  `rail.assignByZone` (default on) a member gets only work whose pick-up (and a storage move's drop) lies in its zone —
  two stacking cranes on a block (sea / land zones overlapping in the middle), the quay cranes along a ship.
  `rail.startInZone` (default off) starts each member at a point drawn in its zone (its own stream), not at its home.
  `rail.laneKey` (empty by default) names a member property, e.g. `level` with `members[i].properties = ["level = 3"]`:
  members with different values are on separate tracks of the rail and pass each other (the level shuttles of one aisle,
  one team per aisle); the order and the gap hold only among members of one value. The lane does not route work: give each
  request a requirement on the same property (`level = 3`) so a member only works on its own lane. Read the
  waits as `resource:<member>.state:ZONE_WAIT`. On a scene's team: `useRail = true`, `rail.axis` / `gap` / `from` / `to` /
  `laneKey` and `members[i].zoneFrom` / `zoneTo`, positions measured from the team's own position along the axis; crane members
  are drawn each at its own place along the rail with `craneView.followRail = true` (view only, off by default; turn the
  team so the cranes' runways lie along the rail). The Ports pack's *STS Cranes* and *ASC Block* come with theirs.
- **Crane rails and vehicles together (all opt-in, off = results unchanged):** `vehicleLength` / `vehicleGap` on a
  traffic-controlled team (a member's own `members[i].vehicleLength`) give a vehicle a body behind its node that holds
  every node within length + gap, so followers queue nose to tail (reserved nodes only; give spurs more length than the
  reach). `rail.crossings` (node ids) with `rail.legs` (`from, to` offsets from a member's position, or `members[i].legs`)
  make a crane close a crossing while its leg stands over it: vehicles wait in `CROSSING_WAIT` and a vehicle never stops
  on one. `rerouteAtCrossings` (and `rerouteRetry`) lets a vehicle take another way round a closed crossing (result
  `reroutes`). `approachBeforeStart` sends a member to a task's first node while the task still waits for something;
  `followRiders` makes a carrier bound for a riding element (a crane's platform) aim at the place it has now and
  re-plan when it moves (`retargets`). Cranes waiting at a crossing count as waiting for the vehicles holding it.
- **A team's members as a reaction's source:** `sourceTeam` on a Reaction listens to every member — `Loading` /
  `Unloading` (a load or unload starts: the item, `signal.stay` = its time), state changes, stops. Visual actions there
  move the member's own parts (a lifting AGV's `Deck`, the Ports *Container AGV Fleet*).
- **`homeNode`** — where idle members start and, with `returnHome = true`, go back to. In the views idle people wait at the free staff places within 5 m of it (place a staff base, a nurses' station or a desk with staff places there), else spaced round it — no setting. **A `Straight` (or `Grid`) team needs no
  node:** its home is the team's own position (`add_team x / z`), and `simulean_set object=Mechanics key=returnHome
  value=true` sends the members back there (a mechanic's corner). Set a `homeNode` (a Transport Node) only when the home
  is elsewhere: `simulean_set object=Forklifts key=homeNode value=N_Dock` (Straight travel: straight lines from and to
  that node; a lone node needs no network). A Network team without one starts at the network's first node;
  `simulean_validate` names it under `info`. **Without `returnHome = true` a member stays where its last job ended**
  (the default). `add_team` takes neither: set them afterwards (the example below).
- **A fleet (Network travel):** give it **`parkingNodes`** (`simulean_set object=Fleet key=parkingNodes value=P1,P2,P3`)
  — members without a home start on them in order, and with `returnHome = true` each goes after a task to the nearest
  free one — or a member its own `members[i].homeNode`. With traffic control, members stacked on one start node queue to
  leave it: `simulean_validate` warns. **Traffic control** (`traffic = true`, Network travel): one vehicle per track
  (the network's segment capacity, or a track's own). With the network's **node capacity** at 1 a vehicle also holds
  the node it stands on — idle and working members too — and takes the next track and its end node together; idle
  members on the routes are driven past and counted (`traffic.idle_passes`), so give such a fleet `parkingNodes` and
  `returnHome`. `trafficDeadlocks = Avoid` (default `Resolve`) lets a vehicle enter a node only when that closes
  no cycle and the traffic can still be scheduled to rest (a banker's check); else it waits. It guarantees that a deadlock
  forms only after an entry it could not certify, on a network with `nodeCapacity = 1`, one-way aisles (two-way only into
  dead ends), every team on Avoid and no preempted moves; give every vehicle somewhere to wait (loop stations with approach
  places, parking off the routes). Read `traffic.uncertified_entries` and `traffic.deadlocks_resolved` (study metrics and
  KPI paths like any statistic): 0 and 0 is the aim; `simulean_validate` warns when Avoid has no reserved nodes or the
  network has two-way aisles between junctions (not inside a traffic zone of capacity 1). It costs about three times a Resolve run. `traffic.wait_max` is the
  longest wait of a vehicle for a track or node (a wait under way included): hours there mean a floor that stopped —
  look for a vehicle standing for good (held under a load) on a node others need. **Traffic zones** — a group of nodes
  that holds at most N working vehicles at once (a one-lane bridge or aisle used both ways, a station's loop, an AMR
  crossing): on the network `simulean_set object=Net key=zones[0].id value=Bridge`, `zones[0].nodes value=B0,B1,B2,B3`,
  `zones[0].capacity value=1` (default none). A vehicle enters only when there is room, with its body all in, waits at
  the edge in `TRAFFIC_ZONE_WAIT` and holds the zone until its tail has left; idle vehicles inside are driven past, as
  on a node. Avoid takes each zone as one resource. Results `traffic.zone:<id>:entries` / `waits` / `wait_total` /
  `occupancy_avg` / `occupancy_max`; factor `network:<id>.capacity`. **Where they help:** a two-way stretch between
  junctions as a zone of capacity 1 is no head-on risk any more (`simulean_validate` stops warning; a one-lane bridge
  goes from forced resolutions to 0 and 0). **Give each zone a place to wait off the through lane** — its entry from a
  side node, not from the main loop, and a way out of its own: a dead-end aisle entered straight from the ring keeps
  vehicles waiting on the ring node the one inside needs to come out (forced resolutions); with a waiting bay and a
  separate exit the same aisles run 0 and 0. Zones of capacity 1 over crossings where vehicles turn (AMR boxes) cost
  certainty: a vehicle inside waits for the node past the box and holds the whole box, and some entries go uncertified
  (a one-way grid with `nodeCapacity = 1` needs no box zone to be deadlock-free; use one only to model the floor's
  rule, at capacity 2–3 if the rule allows). Zones cost run time (about 2–4 × a run without). `turnTime` = time per 90° of heading change at
  a node (traffic control only); `bidirectional` = either end leads, a vehicle backs out of a dead end without turning
  round (default off); `speedLoaded` = the speed with something on board (0 = `speed`; every travel with a
  team speed). A run's `segments` table has each track's traversals, waits and mean occupancy; a walk grid's `footfall` table has, per team (or element whose items walk) and cell of about 1 m, the walks that crossed it and the mean number of walkers in it (present.md). **Member order as a
  study choice:** `namedOrders` (e.g. `Nearest = |distance`,
  `LongestIdle =` empty) and `resourceOrderName = Nearest`; the catalog offers `team:T.resourceOrder` as a choice.
- **Who chooses — `assignment`** (a team key, a study choice `team:T.assignment`): `TaskFirst` (default: each request,
  oldest first, takes the best free member — with `resourceOrder = |distance`, "the nearest free robot per task"),
  `ResourceFirst` (each freed member takes the best request; `requestOrder = |distance` = the nearest task: the request
  field `distance` is measured from that member — any other mode refuses a request order on `distance`) or `Batch` (the
  free members and the waiting single-member requests matched at once, least total distance). `batchPeriod` (time; 0 =
  at every dispatch) makes the requests wait for the next multiple of the period so the batch has a choice — at 0 it
  rarely differs from task first. `assignmentRule` (Batch only): a choice rule `IAssignmentRule` scoring each request ×
  member pair instead of the distance (`simulean_rule_new kind=assignment`). Requests for several members are served task
  first in every mode. Compare the modes with the members' `distance_empty` / `empty_trips` (and `distance`,
  `distance_loaded`) and the team's sums (`team:Fleet.distance_empty`), divided by `tasks` for the empty distance per task.
- **Parking while free — `parkWhenIdle = true`** (needs `parkingNodes`): a freed member with nothing to do drives to
  the nearest free parking node and stays available on the way (a request takes it at once; the move ends at the next
  node of its route). It replaces `returnHome`'s walk.
- **Batteries — the `energy` group** of a team (absent = no energy): `energy.capacity` (any unit: kWh, %),
  `energy.initial` (fraction), `energy.usePerDistanceEmpty` / `usePerDistanceLoaded` (per distance unit), `energy.usePerHourIdle` /
  `usePerHourBusy`, `energy.chargeRate` (per hour), `energy.chargers` (nodes, one member each; absent = it charges where
  it stands). Thresholds are fractions of the capacity: under **`chargeBelow`** at the end of a task a member drives to the
  nearest free charger (or waits in line, not available) and charges to **`chargeTo`**; a free member under
  **`opportunityBelow`** charges at a free charger while staying available — it yields to any request once its charge is at
  least **`releaseAbove`**. Example (the case values of a goods-to-person fleet): `chargeBelow 0.25`, `chargeTo 0.85`,
  `opportunityBelow 0.6`, `releaseAbove 0.35`. Charging is the member state `CHARGING` (not utilisation). The thresholds are
  checked when a task or a charge ends and when a charger frees, not while a member stands idle. Results: each member's
  `charge_avg` / `charge_min` (fractions), `charges`, `energy_used`, `state:CHARGING`; the team's `charge_avg`,
  `charging_avg` (robots charging at once on average — compare with the number of chargers) and `charges`
  (`team:Fleet.charging_avg` as a study metric). In a scene: `simulean_set object=Fleet key=energy.chargeBelow value=0.25`
  (any `energy.*` key turns `useEnergy` on), `key=energy.chargers value=CH1,CH2` (transport nodes), `key=parkWhenIdle
  value=true`; `key=showBatteries value=true` draws a battery bar over each member and lights the `Lamp` of a charger model
  standing on a charger node while a member charges there.
- **Turnaround after each task — the `turnaround` group** of a team (absent = free at once): a member released by a
  task it completed (a bay, a bed, a vehicle) is not free until it is turned round — **`turnaround.time`** (a sampler,
  e.g. `turnaround.time.strategyType Constant`, `turnaround.time.constantValue 0.5`), optionally with a crew of
  **another** team: `turnaround.team`, `turnaround.requirements[j]`, `turnaround.priority` (an expression over the
  member). The member shows `SETUP` during the time (busy) and `WAITING_FOR_RESOURCE` while its crew comes (not busy);
  the crew shows `PROCESSING` with the member as requester. Use it instead of an element of the flow standing for the
  cleaning (the item would wait for it). Results: the member's `state:SETUP` / `state:WAITING_FOR_RESOURCE`, the crew's
  `utilization`. A crew without a time, or of the team itself, fails the build (`simulean_validate` names it). In a
  scene: `simulean_set object=Bays key=turnaround.time.constantValue value=0.5` (any `turnaround.*` key turns
  `useTurnaround` on), `key=turnaround.team value=Cleaners`.
- **A station's request:** `processBy.team`, `processBy.requirements[j]` (`count`, `query`, `label`, `team`),
  `processBy.priority`, `processBy.release` (`EndOfProcess`, `ItemLeaves`, `AtElement` with `processBy.releaseAt`).
  `AtElement`: the member goes with the item until it enters `releaseAt`, or until it leaves the model (a sink, a
  cancellation); `simulean_validate` warns when a way out of the station does not pass `releaseAt`.
  `processBy.crew`: the members who do each job, by name, separated by `;` — an expression over the item and the station
  (`table('Jobs', item.job, 'crew')`, a label `crew`, or a quoted text `'Op1;Op2'`). With names, the job takes exactly
  those members of the team, however many the requirements ask (a job done by fewer people than usual); empty = the
  requirements. A name that is no member of the team is warned and left out.
  A transport — on the **sending** element (it carries every item that leaves it to its next elements):
  `transportBy.team`, `transportBy.priority`, `transportBy.loadTime` / `unloadTime`
  (with `transportBy.overrideLoadTimes = true`; see *Load and unload times* below).
- **A carrier that stays with its load:** `transportBy.release` = `AtDelivery` (default) or `WhenItemLeaves`. With
  `WhenItemLeaves` on the sending element, a carrier that delivers to an element which carries its items on **with the same
  team** stays under the load, HELD and unavailable, while the item is there, then carries it on itself — no new request,
  no empty trip (shelf-lifting robots through approach-queue cells and a pick station). Set it on every element of the chain
  whose next place should keep the carrier (storage cell, queue cells); leave the **last** one (the station sending the load
  back) at `AtDelivery`, or the carrier stays under the load in the storage cell too. Released when the item reaches an
  element that does not carry on with that team, or leaves by any other way (taken off on the spot). One-carrier moves of a
  direct connection, or a Storage System's retrieval for a pull of its published stock (`transportBy.release` on the storage:
  its carrier stays under the load in the pulling queue cell) — not a list transfer or a milk run — into a Queue, lane, Delay, Multi-Server, Picking
  Station, Combiner (its main item) or Separator whose own process does not use that team and whose transport any one member
  can do (no filter, one member). A part fed to a combiner's part port, an item sent to a sink, a stacker or an assembly
  station never keeps its carrier; a separator's contents ask for new carriers, its emptied container keeps its own.
  Read the time under the loads as `state:HELD` of the members / the team (`team:Fleet.state:HELD`); the team's `served`
  counts one request per visit.
- **`team` and `requirements` of a use** (`processBy`, `setup.setupBy`, `transportBy`, `repairBy`, an assembly task's
  `tasks[i].processBy`): `team` is the switch and the **default team**; `requirements` say what each job needs (empty =
  one member of `team`). A requirement without a `team` takes the use's. A use with `team` empty but requirements that
  name their teams is active (a crane of `Cranes` and a driver of `Drivers` need no `processBy.team`); a requirement
  without a team is then a build error (`simulean_validate`) that says to set `processBy.team` or that requirement's
  `team`. Requirements with no team anywhere do nothing: the scene extraction warns.
- **A team's size:** `simulean_set object=Operators key=members value=3` — more keeps the members and adds copies of the
  last one (numbered on: `Operator 3`), fewer keeps the first ones; a study varies it with `team:Operators.members`.
- **A member's labels:** `members[i].properties = skill = 'weld', level = 3`; a requirement picks them with its `query`
  (`skill == 'weld'`); a study varies `team:T.members[skill=weld]`. Conditions separated by `;` must all hold; there is
  no OR (`||`) in a member query — mark the members that may serve with a property (`pool_c = 1`) and ask for it. A
  query with `||`, `&&` or a field no member has is a build error (`simulean_validate` names it).

## Operators at a paced line's stations

A station of a Paced Line can be worked by people instead of (or as well as) fitting parts: `stations[k].hasWork=true`,
`stations[k].workTime` (a distribution, in the model's time unit), `stations[k].operators` (the team) and
`stations[k].crew` (members it takes at once); switch `stations[k].fitsParts` off for a station that only works. When
the work is not done by the next index the line stops and waits: the line's `work_stops` and `work_stop_time` count it
(read them with `simulean_results`). A one-member team per station keeps each operator at their own post.

## Load and unload times of a transport

A carried move is load + travel + unload. The load / unload times come from one of three places:

| Level | Keys | Units |
|---|---|---|
| the element's use (wins) | `transportBy.loadTime` / `transportBy.unloadTime` (distributions) with `transportBy.overrideLoadTimes = true` — setting a time with `simulean_set` or an `apply` `set` turns it on | model time units |
| each member's own | `members[i].loadTime` / `members[i].unloadTime` of the team (numbers) | seconds with the team's `units = Physical`, else model time units |
| the whole team (a study key) | `team:Forklifts.loadTime` / `unloadTime` in `factors` — sets every member's | as the members' |

The element's times win for its moves whenever `overrideLoadTimes` is on; otherwise each member uses its own (0 by
default: a move then takes only its travel). There is no team field of its own: `simulean_set object=Forklifts
key=members[0].loadTime value=30` per member, or the factor `team:Forklifts.loadTime=30` for all of them. A milk run's
empties have their own `overrideEmptiesTimes`, `emptiesLoadTime`, `emptiesUnloadTime` ([warehouse.md](warehouse.md)).

## A stacker crane that serves a store

A stacker crane is a team member that carries items, never a view-only animation: its travel and fork times are model
time and can limit the flow. A storage rack moved by a team travelling between points (Straight) gets a point per lane;
a **resequencing bank drawn as a body store** gets a point per compartment (`slotNodes`, added when its slots exist and
such a team carries its items in or out), so the crane takes and sets down each body at its own compartment. The
Automotive *Selectivity Bank* preset comes with its crane: a *Body Store Cranes* team of one under the bank (Straight,
`speed` 3 m/s, `members[0].loadTime` / `unloadTime` 6 s — the shuttle), the bank's `transportBy`, and two points,
`Store Infeed` and `Store Outfeed`. Wire the put-away yourself: an infeed lane of **capacity 1** whose `location` is
`Store Infeed` and whose `transportBy.team` is the crane, connected to the bank (it holds one body and blocks while the
crane is busy); the outfeed's `location` is `Store Outfeed`. Read the crane with `simulean_results` (the team's
`utilization`, `tasks`: one put-away and one retrieval per body), the infeed's `content_max` (1) and blocked share,
and the line's starvation downstream. A released body waits in its compartment for the crane; the bank takes its next decision once it has left.

## A transport network (vehicles on tracks)

```json
[{"op": "add", "type": "Transport Network", "name": "Net"},
 {"op": "add", "type": "Transport Node", "name": "N_Dock", "x": 0, "z": -4, "parent": "Net"},
 {"op": "add", "type": "Transport Node", "name": "N_Rack", "x": 10, "z": -4, "parent": "Net"},
 {"op": "connect", "from": "N_Dock", "to": "N_Rack"},
 {"op": "add_team", "name": "Forklifts", "members": 2, "kind": "forklift", "travel": "Network"},
 {"op": "set", "object": "Forklifts", "key": "speed", "value": 1.5},
 {"op": "set", "object": "Forklifts", "key": "network", "value": "Net"},
 {"op": "set", "object": "Forklifts", "key": "homeNode", "value": "N_Dock"},
 {"op": "set", "object": "Rack", "key": "location", "value": "N_Rack"}]
```

- Nodes **must** be children of the network (`parent=Net`): a node elsewhere is not part of it (it is a plain point,
  enough as a Straight team's `homeNode`). `connect` between two nodes makes a two-way track (its length is the
  distance).
- With `travel = Network`, every element a member works at or carries from / to needs a `location` (a node of the
  network); a transport between elements without one fails at run time. `network` empty = the scene's.
- `Straight` travel needs no network: each element without a location gets a point in front of it. It goes **through**
  whatever stands between (a straight line, no obstacles): members that must walk round machines, walls or decoration
  need `travel = Grid` and a Walk Grid (`walkGrid`) — like Straight, a Grid team needs no location nodes (each element
  without one gets the point in front of it, the team without a `homeNode` starts at its own position). The grid's bake reads the scene's models — station models,
  decoration placed with `simulean_place_model`, building-kit walls (their doors stay open), colliders where there are
  any — between the floor and `obstacleHeight`, with `clearance` around them; floors, floor zones and markings stay
  walkable, and each element's work place in front of it, the transport nodes and a closed model's location node stay
  reachable. **Re-bake after moving things:** `simulean_invoke object=<grid> action=Bake`; never hand-write its `rows`.
  Kit doors and bay curtains are walked through (library metadata); correct the rest with the grid's lists:
  `simulean_set <grid> exclude "Low Table,Counter"` (blocks nothing) / `include "Barrier Zone"` (blocks its footprint) —
  a run bakes again when the lists changed. `simulean_validate` fails when a work place, way in / out or node of an
  element served by a team on the grid cannot be reached (a room behind a wall without a door): open it or exclude the
  obstacle, then bake. With a grid in the scene, items moved in no time are drawn walking along it (view only).
  A grid saved before the model bake existed has `source = Colliders` (library models have no colliders: it blocks
  nothing) — `simulean_set object=<grid> key=source value=CollidersAndModels`, then bake.
- **Where a team stands:** `add_team` without `x` / `z` places it in front of the model (not at the origin, on an
  element); its members stand at the `homeNode` when it has one, else at the team. Overlaps (`simulean_apply`,
  `simulean_validate` `info`) include the members.
- **Read it back:** `simulean_model` gives the `network` — its `nodes` (`N_Dock (0, -4): Rack`: position x, z and the
  elements located there), its `tracks` with their lengths (`N_Dock – N_Rack: 10`; `→` one-way) and the `teams` on it;
  `simulean_model object=network` (or the network's name) answers it alone.
- **Taking tracks out:** one track, `simulean_disconnect from=N_A to=N_B`. Many at once — a dead-end chain of nodes
  `In 1a.0 … In 1a.14` hanging off `StageTail 1a` — by the names of their ends, one call and one undo step:
  `simulean_set object=Net key="edges[nodeA=In 1a.*|nodeB=In 1a.*|nodeA=StageTail 1a|nodeB=StageTail 1a]" remove=true`
  (`|` between alternatives, `&` between terms that must all hold: `edges[nodeA=N_A&nodeB=N_B]`; a track is matched by
  `nodeA` or `nodeB` as drawn, so name both). The answer lists the tracks removed (`In 1a.3 – In 1a.2`) and how many are
  left; a match of nothing is refused, listing the tracks there. `simulean_remove` of a node takes its tracks with it.

## Request order and priority

`processBy.priority` (an expression, default 1) is only a property of the request: **the team's queue uses it only
when its `requestOrder` sorts by it**, else first come, first served. Preemption always compares it.

- Serve by priority: `simulean_set object=Operators key=requestOrder value="|priority desc"`.
- A request reads its load and its destination: `item.x` (the item carried / worked on, e.g. `|item.due`) and
  `destination.x` (where a carrier takes it, e.g. `|destination.content`: the emptiest platform first), next to
  `origin.x` (the requester, `|origin.content desc`: the fullest origin first); a storage's move also reads `lane.x`
  (the lane it works at: `lane.level`, `lane.id`, a lane property).
- A requirement can compare a member with the request it serves: `level == lane.level` (an unquoted rooted name on the
  right; `'lane.level'` in quotes stays text) — a shuttle serves only the moves of its level. The member field must be a
  property some member has (an error names it otherwise).
- Compare dispatch rules in a study: `namedOrders[0].name = Urgent`, `namedOrders[0].query = |priority desc`,
  `namedOrders[1].name = Oldest`, `namedOrders[1].query = |oldestItemTime`, then `requestOrderName = Urgent`; the factor
  `team:Operators.requestOrder=Urgent|Oldest`.
- Which member takes a request: `resourceOrder` (a query over the members; default the longest idle).
- `simulean_model section=logic` shows every requester's priority whenever the team can tell them apart.

## Preemption

`processBy.preemption = Resume` (the interrupted job goes on later with its remaining time), `Restart` (starts again),
`Abort`; it takes a member from a request of lower priority whose `processBy.preemptable = true`. **`preemptable` is on
by default** for every use but a repair crew (`repairBy.preemptable = false`): as soon as one use of a team has a mode and
a higher priority, it can take members from every other use of that team — set `preemptable = false` on the work that
must not be interrupted. `simulean_model section=logic` says on each preemptable use who can take its members
(`preemptable by Rush CNC`). Give the team `requestOrder = |priority desc` too, so waiting requests are served by
priority.

**Which use needs the mode:** only the one that takes members (a strictly higher `priority` number wins). Its mode also
decides how the job it interrupts goes on (`Resume`: the remaining time; `Restart`: from the start), whatever the
interrupted use's own mode; the interrupted use needs only `preemptable = true` (the default), and a mode of its own
only for its members' breakdowns (*What counts* below). The taken job asks the team again: any member may take it over
(the team's `resourceOrder`), not necessarily the same one (`jobOnMemberStop = WaitForSame` is for member stops only).
Statistics:
`team:T.preemptions`, `team:T.interruptions`, `Station.interruptions`, `Station.interrupted_time`,
`Station.interrupted_time_avg`.

**What counts:** `team:T.preemptions` = tasks taken by a request of higher priority; `team:T.interruptions` = those plus
the tasks a member's own breakdown or shift end (an Immediate stop) interrupted; `Station.interruptions` = the station's
jobs interrupted either way. **A member's stop interrupts only a job whose use has a preemption mode**
(`processBy.preemption` ≠ `None`): a preemptable station without a mode loses its member to priority (counted), but a
breakdown of its member does not interrupt it — its process runs on, as without preemption. To have breakdowns
interrupt (and count) at a station, give its `processBy.preemption` a mode (`Resume`). `simulean_validate` says so under
`info` for each station that uses a team with member breakdowns and has no mode.

## Jobs that need more than one team, holding and waiting

- Two teams (a crane and a driver): one requirement per team, `processBy.requirements[0].team = Cranes`,
  `processBy.requirements[1].team = Drivers`; `processBy.acquire = InOrder` holds the first while it waits for the next,
  the default `AllAtOnce` never holds and waits (`InOrder` in opposite orders can deadlock: `simulean_diagnose`).
- An Assembly Station task with its own crew: `tasks[i].processBy` (the same keys); what it does not set is the
  station's `processBy`.
- Each item in its own place (a patient in its bay through the stations of a treatment area): give the elements the
  places as `workNodes` and `slotLabel = bay` (Multi-Server, Queue, Delay, a Combiner for its main item). An item whose label `bay` holds a work node's
  id is worked on there (the process resources walk to it) and set down / collected there by its carrier (an item that
  walks by itself still walks between the locations), and drawn there: its carrier on the bay model's `Place_Carrier_0` /
  `Place_Carrier_1` within 2 m of the node, an item without a carrier on a `Place_Occupant_Lie_0`, else on the node; an
  item without the label, or naming no work node, uses the element's `location` (a warning once). Set the label when the
  place is chosen (`exitLabels` of the allocating station, or a Combiner that matches the item with a place token and
  has `copyComponentLabels = true`). Refused by the build: `slotLabel` without `workNodes`, or on a
  queue with `ridesOn`.
- Do not start what cannot leave: `reserveExit = true` (Multi-Server, Combiner, Picking Station, Delay). A job waiting for its
  promised place downstream shows **BLOCKED** (its item is in the station; `state:BLOCKED` counts that wait). On a Delay
  the item's delay starts only once its place is reserved (a swap into a station place, e.g. a tote moving from the
  pre-place onto the pick place).
- The part waits upstream until the operator is there: `processBy.acquireBeforeEntry = true` (Multi-Server only).
- A limit on a wait: `processBy.maxWait` (a time or an expression; it runs from the request until every requirement is
  granted — with `acquireBeforeEntry`, until the part enters) with `processBy.onTimeout` = `KeepWaiting`, `GiveUp`
  (frees what it holds and asks again) or `Reroute` (`processBy.timeoutTarget`); a Queue's customers renege with
  `maxWait`, `onTimeout = Reroute`, `timeoutTarget` (no connection needed: the target gets a link of its own; a
  connected target is also a normal route); a list puller `pullMaxWait` (and `pullsInTransit`: pulls under way at once, default 1 — raise it so a station fed
  by carriers from a list is not starved while its single pull travels). While the target is busy a timed-out item keeps
  its place and leaves by whichever comes first, so `timeouts` can exceed the target's `input`. Statistics on the
  element that waits: `timeouts` (every timeout, whatever the action, `GiveUp` included), `timeouts:resource`,
  `timeouts:queue`, `timeouts:list_pull`. A reaction on `WaitTimedOut` acts on the timed-out item
  ([logic.md](logic.md)).
- At most N in a zone: a token pool — a team of N members with `travel = Abstract` (`simulean_add_element
  type="Token Pool"`) required by the zone's stations (`acquire = InOrder` before their own crew), never a counter
  property kept by reactions.

## Downtimes, shifts and repair crews

A downtime is a tool: `simulean_add_element type=Downtime name=CNCFailures`, then:

| Key | Values |
|---|---|
| `kind` | `MtbfMttr` (failures), `Shift` (a calendar), `Timetable` (`rows[i]`: `start`, `duration`, `target`), `Periodic` |
| `id` | the downtime's name in paths (`downtime:<id>.…`) and in `simulean_model`; empty (the default) = its object name — leave it empty (`simulean_set` always takes the object name) |
| `downtimeEnabled` | `false` = it stops nothing (its statistics read 0); a study switches it as `downtime:Id.enabled=true\|false` |
| `targets` | the elements it stops (names, comma-separated); `teamTargets` the teams whose members it stops; `teamMembers` = a condition on their properties (`shift == 'day'`, as a requirement's): only those members (empty = all) |
| `timeToFailure`, `timeToRepair` | distributions (`ExponentialMean~2400`); `basis` = `CalendarTime` (each time to failure counts from the end of the repair) or `BusyTime` (only while the target is `PROCESSING`) |
| `shiftPattern`, `holidays`, `extraWindows` | `Mon-Fri 06:00-22:00` (needs the clock's `startDateTime`); `extraWindows` adds dated working time on top: `2026-11-14 06:00-14:00` (a Saturday), `2026-11-16 22:00-24:00` (overtime), also on a holiday |
| `periodicFirst`, `periodicPeriod`, `periodicDuration` | a periodic stop, in model time units (`periodicUntil` with `useUntil = true`) |
| `mode` | `KindDefault` (the default: `AfterCurrent` for a Shift, `Immediate` for the other kinds), `Immediate` (the work in hand pauses) or `AfterCurrent` (the job in hand finishes first, then the stop starts and lasts its whole duration — a row 30+20 on a job 0..100 stops 100..120; a Shift's stop still ends at the next window). By design a Timetable's return moves with the overrun, so a fixed-hour calendar written as rows drifts day after day (125-min jobs: back at 06:20, 06:40, 07:00…): **for stops at fixed clock times use `kind = Shift`**. Rows that wait for the same job overlap under `overlap = Allow` (the default: the shorter is absorbed); `overlap = Serialize` queues them; `blockOutput` left at its default blocks the finished items only with `Immediate` |
| `stateName` | the state the targets show while stopped, read as `state:<stateName>`; empty (the default) = the kind's: `BREAKDOWN` (MtbfMttr), `STOPPED` (Timetable), `OFF_SHIFT` (Shift), `SCHEDULED_DOWN` (Periodic) — or set a name of your own (`LUNCH`, `CALLED_AWAY`) |
| `repairBy.team`, `repairBy.requirements`, `repairBy.priority`, `repairBy.preemption` | a repair crew: the repair waits for a member of that team; `timeToRepair` is then the repair work alone, from the member's arrival (the stop lasts the wait, the travel and `timeToRepair`) |

- **Several targets = independent copies.** The build makes one generator per target (a team target: per member), so
  each target has its own failure clock (its own random streams, keyed `<downtime>:<target>`), its own stops and its own
  repair: a failure of one target does not stop the others, and with a repair crew each stop asks the shared team for
  its own member (two failed targets, one mechanic: the second waits). One Downtime on `CNC_A, CNC_B` behaves as two
  Downtimes with the same settings; over all its targets `stops`, `downtime_total`, `downtime_scheduled`, `repairs` and `repair_waits` are
  summed, and the means pooled over every repair: `repair_wait_avg` weighted by each target's `repair_waits` (crews
  arrived), `repair_time_avg` by its `repairs` (completed) — a repair still open at the end counts in the wait only;
  `downtime:Id@CNC_A.<statistic>` each one's. A `Periodic`, `Shift` or `Timetable` stop is the same schedule on every
  target (a timetable row with a `target` only on that one).
- **A single stop at time T:** `kind = Timetable`, `rows[0].start = T`, `rows[0].duration = D`.
- **A member's breakdown** (`teamTargets = Operators`): the team's `jobOnMemberStop` decides — `HandOver` (the default:
  the job asks again and any other member takes it) or `WaitForSame` (the job waits for that member) — for a job whose
  use has a preemption mode (above, *What counts*). Each member has its own failures: `downtime:Id@Operators_1.stops`
  (the member's name; an unnamed member is `<Team>_<n>`).
- **A crew's working calendar** (`kind = Shift` or `Timetable`, `teamTargets = Welders`): each member is off
  (`OFF_SHIFT` / `STOPPED`) outside its hours, not held by the station, and its busy time leaves the night out (its `utilization` is still over the whole run;
  over the time on shift: an element's `utilization_onshift`). To
  pause the job in hand at the end of a shift: the downtime's `mode = Immediate` **and** `processBy.preemption = Resume`
  on the station's use (*What counts*, above: a member's stop interrupts only a job whose use has a preemption mode); the
  station shows `WAITING_FOR_RESOURCE` meanwhile and the team's `jobOnMemberStop` gives the job to another member or
  waits for the same one. With the shift's default (`AfterCurrent`) or no preemption mode the job runs to its end.
  (`Restart` repeats the whole job: one longer than a shift never ends.)
- **A roster: groups of one team on different shifts** (`teamTargets = Nurses`, `teamMembers = shift == 'day'`; in a
  config the target `Nurses[shift == 'day']`): one Shift downtime per group, each stopping only the members whose
  properties meet its condition (give each member `shift = 'day'` / `'night'` in `members[i].properties`); the team stays
  one pool, so a requirement may still ask for any member. The build fails (and `simulean_validate` names it) on a
  condition no member meets, a field no member has, an expression (`||`), an element in place of a team, or groups that
  overlap (a member twice in one downtime). **On-shift utilisation of a group** is a model KPI over its members — a
  team has no `utilization_onshift`, and `team:T.utilization` counts the night and the other groups:
  `kpis = day_onshift = (stat('N1', 'utilization') + stat('N2', 'utilization')) / (2 - stat('N1', 'state:OFF_SHIFT') - stat('N2', 'state:OFF_SHIFT'))`
  (the members by name; a member alone: `stat('N1', 'utilization_onshift')`).
- **The paths to copy:** `simulean_model object=<team or downtime id>` — each team's and downtime's `metrics` list the
  path, the statistic names and, for a downtime on several targets, `eachTarget` with the target names (a team target's
  members), e.g. `{"path": "downtime:operatorFail.<statistic>", "statistics": "stops, downtime_total, repairs, …",
  "eachTarget": "downtime:operatorFail@<target>.<statistic>", "targets": "Op1, Op2"}`. A downtime also shows its `stateName` and, a
  Timetable, its `rows` (`start+duration target state mode`, the first 8; `detail=full` all); `section=logic` lists every
  downtime with its `targets`.
- Statistics: `downtime:Id.stops`, `downtime:Id.downtime_total` (the time the targets actually stood — an AfterCurrent
  stop from the end of the job in hand; equal to the target's `state:<stateName>` time), `downtime:Id.downtime_scheduled`
  (the stop time as scheduled: each stop's duration; a Shift's off-shift windows); with a repair crew `downtime:Id.repairs` (completed),
  `downtime:Id.repair_waits` (crews arrived, i.e. repairs started), `downtime:Id.repair_wait_avg`,
  `downtime:Id.repair_time_avg` (one target of several: `downtime:Id@M1.repairs`).
  `downtime:Id.repair_wait_avg` = the mean time from the stop's start to the crew's arrival at the element (the wait for a free
  member **and its travel**), over the crews that arrived; `downtime:Id.repair_time_avg` = crew there → end of the repair (a
  pause of a preempted repair included), over the repairs completed. The stop lasts the wait + the repair. Every time
  statistic is in the model time unit.
- Timed work of a station is paused by a stop and goes on afterwards; a team's member statistics are in the
  `resources` block of a run with `detail=full`; study metrics read the team (`team:Operators.utilization`,
  `team:Operators.state:HELD`).
- **`team:T.utilization`** = the members' mean busy share: `PROCESSING`, `SETUP`, travel (empty and loaded),
  `LOADING`, `UNLOADING`, `HELD` (assigned but kept waiting: for the part, the job's other members, room downstream or
  its item leaving), `WAITING` and `TRAFFIC_WAIT` count as busy; `IDLE`, `WAITING_DEPARTURE`, `CHARGING`,
  `STARVED_VEHICLE` (a crane of a work sequence waiting for a vehicle) and the stop states
  (breakdown, call-away, shift off) do not. Hands-on time alone: `team:T.state:PROCESSING` (+ `state:SETUP`); the
  `state:X` shares add up to 1. At a machine that breaks down mid-job the operator stays with the job, `PROCESSING`,
  until the process ends (no preemption mode needed or used): that time counts in its `utilization` and its
  `state:PROCESSING`.
