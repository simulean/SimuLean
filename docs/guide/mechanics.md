# How a SimuLean model runs

The mechanics every element shares: how items move, how they are routed and admitted, labels, the end of a run,
downtime and calendars, resources, lists, reactions and random numbers. Per-element details:
[elements.md](elements.md). ⚠ marks behaviour that often surprises.

## Items move by push, and wait by pull

- An element that finishes with an item **offers** it to its next elements (its connections, in order). The **output
  strategy** picks one; the receiver accepts or refuses (capacity, its input strategy, a stop).
- A refused item **stays where it is** and the element shows BLOCKED. Nothing retries on a timer: when a receiver gets
  room it **notifies** the elements that feed it, which offer again. Several feeders are served in turn (round robin,
  starting after the last one that sent).
- An element hands over one item per notification, so a long chain moves item by item, all at the same instant.
- **Events at the same time run in the order they were scheduled**; the model's elements start in Hierarchy order, so
  simultaneous first events follow it (moving an object in the Hierarchy may change seeded results; renaming does not).

## Routing (output strategies)

Key `outputStrategy.strategyType` on the sending element:

| Strategy | Chooses | ⚠ |
|---|---|---|
| `FirstAvailable` (default) | the first next element, in connection order, that accepts now | the order of the connections matters: connect a sink last, for it always accepts (a warning says so) |
| `RoundRobin` | the next one after the last chosen, among those that accept | skips busy ones (not a strict cycle) |
| `ShortestQueue` | the lowest content among those that accept | ties in turn: the first tied output after the one chosen last (connection order) |
| `MostAvailableCapacity` | the most free capacity | a sink (unlimited) ranks last |
| `Probability` | output i with weight w_i (`outputStrategy.weights` = `6|3|1`, in connection order) | drawn once per item and **kept**: the item waits for that output, never redrawn |
| `Expression` | the output index (0-based) computed by `outputStrategy.routingExpression`, e.g. `item.type == 'A' ? 0 : 1` | the item waits if that output is busy; out of range = never sent; a text that is not a number is refused (a name: `TowardDestination`) |
| `PriorityBased` | first available for items with priority > 0, else shortest queue | |
| `TowardDestination` | the output on the shortest route (over the connections: a lane counts its length, a Transfer its legs) to the element named by the item's label `outputStrategy.destinationLabel` (default `dest`) | `loadWeight` spreads traffic; with `requireRoom` an output with room now, else `fallbackOutput` (a recirculation); without it the item waits for its best output |
| `BestScore` | the next element with the highest `outputStrategy.scoreExpression`, evaluated once per next element (`out.x` = that element, `item.x` = the item), e.g. `out.speed - out.content` or `count(out.name, 'family', item.family)` | ties go to the first in connection order; `whenBestFull = Skip` (default) scores only those with room, `Wait` waits for the best; no random functions |
| `Rule` | the next element with the highest score of a rule of your own, in C# | only when no expression gives it: [Choice_Rules.md](../../Assets/Docs/Choice_Rules.md) |

Routing **by label**: an `Expression` on the label, or an input strategy on each receiver with `FirstAvailable`.

## Admission (input strategies)

Key `inputStrategy.strategyType` on the receiving element: `Default` (everything), `SingleLabel` (a label equal to a
value: a number a numeric label, a text a text label), `MultiLabel` (any of several label / value records), `Condition` (an expression over the item and the element).
Capacity is checked apart. ⚠ A Combiner uses its pull mode instead ([elements.md](elements.md#combiner)).
- A refused item is offered again when the receiver frees a place, ends a stop or is released, **and when an element
  property the condition reads is written** (`element.open == 1`, `get('Gate', 'open') == 1`; a reaction's *Set Element
  Property*), **and when an element or list it reads changes** (`element.content`, `content('Buffer') < 5`,
  `origin.content`, `count('L', …)`, `list('L', 'content')`: an item entering or leaving, a push or a pull). ⚠ A
  condition over something that changes with no event — `now()`, a table, a team's state, a time-weighted statistic — is
  not evaluated again by itself: a reaction's **Retry** action offers the receiver again (on a clock signal).
- **Merge priority** (`inputStrategy.priority`: the feeding elements served first, highest first; `priorityLimit`): a
  freed place goes to the first of them that has an item for it, the others after them in turn — the main line before
  a side spur. With `priorityLimit` = n > 0, after n items in a row from the inputs ahead while one behind them waits,
  the waiting one takes the next place (1 = alternate while both wait); 0 = strict (a busy line starves the spur). The
  admission rule still decides on every item. Only elements connected to it may be named.

## Labels

- An item carries **labels** (numbers or texts). A Schedule source turns its table's extra columns into labels;
  `createLabels` sets them as a source creates the item, `entryLabels` / `exitLabels` as items enter or leave an
  element — all `name = expression` records, in order (text constants quoted: `sku = '007'`). Labels are undone if the receiver refuses the item.
- ⚠ Routing and admission of a hand-over are decided **before** that hand-over's labels are applied; the receiver's
  process time and its own routing see them.
- Expressions read `item.<label>` and the built-ins `item.id`, `type`, `priority`, `created` (when the source created
  the item), `age` (now − `created`: since creation, not since entering this element), `content` (the items it carries:
  a container's sub-items, 0 for none); a label named like a built-in hides it. Language: [`Assets/Docs/Expressions.md`](../../Assets/Docs/Expressions.md).
- Compound items (assemblies, stacks, picked orders) carry their parts as sub-items; ⚠ expressions read only how many
  (`item.content`), not the parts themselves; a Separator or a Line-Side Unpacker takes them back out.

## The end of a run

- `horizon` (or the clock's) always ends the run; the statistics include the last interval.
- **End condition** `StopAt` + `StopAtCount`: the run stops when the named elements (any, not only sinks) have received
  the count between them. The count starts with the observed period: the warm-up resets it, as it resets the statistics.
- `StopWhenEmpty`: the run ends when nothing can happen any more — **empty** (no items), **finished** (items only at
  rest: in end buffers, kept, or surplus), **stalled** (items waiting, nothing able to move them) or **deadlock**
  (stalled with an element blocked or waiting for a resource). ⚠ A source with an endless arrival process always has
  a next event, so its model never "ends" before the horizon. A night off shift is not a stall: the monitor waits for
  the next shift before it judges. Failures in calendar time and periodic / timetable stops do not hide a stall: the
  check runs beside them.
- `StopWhenNoProgressFor` (the clock's *Stop When No Progress For*, model time, 0 = off): the run ends with the reason
  **NoProgress** when no item has entered or left any element for that time while items wait — the way to catch a stall
  beside an `Every` reaction or another periodic signal, which keep the run from ever becoming idle. Choose it longer
  than the longest process, stop or break; a night off shift is never taken for it. Studies: `noProgress=T`;
  `simulean_diagnose noProgress=T`.
- **Warm-up** (`warmup`): at that time the statistics restart (counts, stays, tallies, states, resources, lists,
  generators, reactions); items, work and stops stay as they are. An item that entered before and is recorded after it
  keeps its full `age`.

## Downtime and calendars

Stops come from **downtimes** (generators), **shifts** and **reactions**. Details:
[`Assets/Docs/Downtime_And_Calendar.md`](../../Assets/Docs/Downtime_And_Calendar.md).

- **Immediate** stop: the element's timed work **pauses** and later resumes with its remaining time (the item stays,
  nothing is lost or restarted); input and output are blocked.
- **AfterCurrent** stop: the work in progress finishes; new items are refused; output stays open. ⚠ The stop shows
  when no timed work is left — a queue shows it at once while still holding items and **keeps releasing them**. The
  stop is **delayed, not cut**: a timetable row, a periodic stop, a repair and a reaction's stop for a time last their
  whole duration from the end of the job in hand (a row 30 + 20 on a job 0..100 stops 100..120); a Shift's stop still
  ends at the next window (shorter by the overrun). Rows that wait for the same job overlap unless the timetable
  serialises them.
- Generators: **MTBF/MTTR** (default BREAKDOWN, Immediate; time to failure in calendar or busy time), **Timetable**
  (STOPPED, Immediate; rows of start / duration, with an overlap policy), **Shift** (OFF_SHIFT, AfterCurrent, with
  holidays), **Periodic** (SCHEDULED_DOWN, Immediate; first, period, duration) — a Downtime's empty state and *Kind
  Default* mode take these. Stops from several sources stack: the element runs again when all have ended.
- ⚠ What a stopped Source does with its arrivals is its *On stop* (`arrivalsOnStop`): *Hold* (the default: they wait and leave when the stop ends), *Pause* (none come meanwhile) or *Lose*
  (they come and are dropped, counted in `lost_arrivals`). An Agenda's releases are at
  fixed times too.
- A downtime's *Repair by* sends a crew (a team, its requirements, a priority and a preemption mode): the element is
  WAITING_FOR_REPAIR until the whole crew is there, then the repair time runs (BREAKDOWN) and the element resumes.
- Preemption is opt-in, per resource use (*Preemption*: None / Resume / Restart / Abort; priority default 1, the larger
  wins): a request may take a member from work of strictly lower priority, and a member's Immediate stop interrupts only
  work whose use asked for it (the team's *On Stop*: hand it over, or wait for the same member). Without it, a stop does
  not take resources away from paused work and an operator's breakdown does not interrupt a process.
- What can be taken (every element that uses resources): a member walking to its station; working during the process
  (only that job waits — one slot, one assembly task, one dock front, the stacker's cycle, the sequencing step — then
  goes on with its remaining time, Resume, or starts again, Restart); working its own time (*Own Time*: another member
  finishes it); holding an item after the process (*Item Leaves*: another member replaces it). Carriers only empty, on
  their way to the pick-up: **a loaded carrier always delivers**. Several carriers moving one load gather at the pick-up:
  one taken there is replaced while the others wait (HELD); once loaded none is taken, and a stop of one pauses them all.
  Abort takes only work without an item (never a station's job or a carried load). A milk-run train is never taken.
- ⚠ An Immediate stop whose repair needs the operator the stopped station holds is a deadlock — use AfterCurrent, or
  give the repair a preemption mode and a higher priority than the station's use.
- `downtime_total` counts the time actually stopped within the observed period (an AfterCurrent stop from the end of
  the job in hand; a stop still running at the end up to the end) — the target's time in the stop's state;
  `downtime_scheduled` the stop time as scheduled (each stop's planned duration).

## Resources

A **team** (`UnityResourceTeam`) has **members** (task executors: operators, robots, vehicles, cranes) and a dispatcher.

- **Process resources** (`processBy` on a station): the item enters, the station requests the team, and processing
  starts when every required member has arrived. **Release**: at the end of the process (default), when the item
  leaves (kept while blocked), when it enters another element (`ReleaseAt`), or after their own time (`HoldFor`).
- **Setups** (the *Setup* section of a Multi-Server, Combiner or Picking Station): a changeover before the process —
  *When* None (default), Each Item, or Label Change (only when the item's label, e.g. `type`, differs from the previous
  item's **at the same slot**; the first item of a slot pays one with *First Item*, the default). *Setup Time* is any
  distribution (its own random stream). *Setup By* a team: its members come, the station and they are SETUP, then they
  are free and the process's resources are asked; no team = the machine alone (even when the process needs an
  operator); *Keep For Process* with Setup By = the Process team: the process's operators come once, set up and process.
  A stop pauses a setup. Results: `setups`, `setup_time`, `setup_time_avg`, `state:SETUP` (utilisation counts only
  PROCESSING).
- **Transport resources** (`transportBy` on the sending element): every item gets its own carrier (unless the team has a *Capacity* and *Rounds*, below) — travel empty to the
  origin, load, travel, unload, deliver. The destination is chosen among those with room, counting items on their way.
  A requirement of several carriers (count > 1) makes them gather at the origin, then move the load together.
  `transportBy.release = WhenItemLeaves`: the carrier stays under its load (HELD) while the item is in a next element that
  carries it on with the same team — queue cells, a station working on it — and carries it on itself, with no new request;
  it is released at an element that does not carry it on (a shelf-lifting robot through a pick station's approach queue).
  On a Storage System the same key keeps the carrier of a retrieval pulled from its published stock under the load in the
  pulling queue cell, so a pod's whole visit — cell, queue cells, station, back to its cell — is one request.
- **Several loads per trip**: a team's *Capacity* and *Rounds* (*Same Pick Up*: the others that wait at the same place; *Any Pick Up*: it goes on to other places until it is full), with the *Load Size* of each item and, if wanted, *Fill Wait* to
  wait for more. A load can have a time before which it is not delivered (*Not Before*) and one after which it is late (*Due Time*). All of it: [Resource_Primitives.md](../../Assets/Docs/Resource_Primitives.md#6-who-chooses-task-first-resource-first-or-a-batch-fleet-allocation).
- **Requests** are all-or-nothing (every requirement at once) and served in `RequestOrder` (default first come; e.g.
  `|priority desc`); members are chosen by `ResourceOrder` (default longest idle; `|distance` = nearest). A
  requirement can filter by a member's properties (skills): `count#query#label`.
- Travel models: **straight** (the default of a team in a scene: straight lines between the elements at the team speed,
  no obstacles; each element without a location gets a point in front of it, the team starts at its own position),
  abstract (instant, no positions: a logic model), network (+ traffic), travel matrix, walk grid (round obstacles), axes,
  physics (Unity, calibrated for headless runs). Every team is seen in Play; an abstract one stands still.
- An idle member stays where its last task ended, unless the team's **Return Home** (`ReturnHome`) is on: then after
  each task (one whose break began then: after the break, if there is no work for it) it walks back to the home node and is free only there (a waiting point; the walk is busy time).
- A member can have a **home of its own** (`members[i].homeNode`), and a network team **parking nodes** shared one
  member each (`parkingNodes`): members without a home start on them in order, and with Return Home each goes to the
  nearest free one after a task — a fleet spread over the floor instead of stacked on one node (with traffic control,
  vehicles stacked on one node queue to leave it; `simulean_validate` warns).
- **Who chooses** (a team's *Assignment*, `assignment`): *TaskFirst* (the default) — each request, in request order,
  takes the best free member by the member order; *ResourceFirst* — each free member, in member order, takes the best
  request by the request order read for that member (the request field `distance` is from that member to the request's
  location, so `requestOrder = |distance` is "nearest task first"); *Batch* — the free members and the waiting
  single-member requests are matched at once at the least total distance (or an assignment rule's score), every
  *Batch Period* (`batchPeriod`; 0 = at each dispatch, which rarely differs from task first: the period gives the batch
  a choice). A batch decides who goes where, never which requests wait, so no request starves; requests for several
  members are served task first in every mode. Compare the modes with the fleet's `distance_empty` and `empty_trips`
  (Results ▸ resources). With *Batch*, a **planner** of your own can decide the work of the team: a heuristic or an optimisation model, in C# or Python ([Planners.md](../../Assets/Docs/Planners.md)).
- **Speed limits**: a track can have a *Max Speed*, and a class of road its own; the team's *Route By* takes the shortest way (the default) or the fastest ([Road_Networks.md](../../Assets/Docs/Road_Networks.md)).
- **Batteries** (a team's *Use Energy* ▸ *Energy*, any member: a robot, a forklift, an electric crane): a capacity and an
  initial charge, use per distance (empty / loaded) and per hour (idle / busy), a charge rate per hour, the chargers
  (nodes of the network, one member each) and four thresholds, fractions of the capacity. A member under *Charge Below*
  (`chargeBelow`) when it finishes a task goes to the nearest free charger — or waits in line for one — and charges to
  *Charge To* (`chargeTo`) in the state **CHARGING** (not busy, not available; a stop pauses the charge). **Opportunity
  charging**: a member freed with nothing to do under *Opportunity Below* (`opportunityBelow`) drives to a free charger
  and charges while **staying available** — a request takes it at once, the charge stops where it is; one started under
  *Release Above* (`releaseAbove`) is not available until it reaches that level. **Park When Idle** (`parkWhenIdle`,
  needs parking nodes) sends a member freed with nothing to do to the nearest free parking node, available on the way.
  A stop in the middle of a charge pauses it, and it goes on until the level asked for. The thresholds are checked when a task, a walk home, a charge or a stop ends and when a charger frees, not while a
  member stands idle; a member that runs flat works on (one warning). Read `charge_avg`, `charging_avg` and `charges`.
- **Traffic control** (a network team's *Traffic*): a track holds one vehicle (the network's *Segment Capacity*, or the
  track's own *Capacity*), either direction; a vehicle waits at a node (`TRAFFIC_WAIT`) for the next track. With the
  network's **Node Capacity** at 1 or more a vehicle also holds the node it stands on — while idle, parked, loading
  or waiting too — and takes the next track and the node at its end together, so two vehicles never share a node.
  Idle vehicles on a route are driven past and counted (`idle_passes`): park the fleet off the routes.
- **Deadlocks** (vehicles each waiting for what the next one holds): by default (*Deadlocks = Resolve*) the vehicle
  that closes one is let through and it is counted (`deadlocks_resolved`). *Avoid* lets a vehicle enter a node only
  when that closes no cycle and the traffic can still be scheduled to rest along the routes it knows; otherwise the
  vehicle waits where it is. It needs the network's *Node Capacity* (1), one-way aisles (two-way tracks only into dead
  ends such as cells, parking places and chargers), every team on the network on *Avoid*, and somewhere for every
  vehicle to wait: stations as loops off the aisle (a lane in, the bay, a lane out) with as many approach places as
  vehicles may queue, parking places off the routes. Then no deadlock forms unless an entry could not be certified —
  counted in `uncertified_entries` (a saturated floor, vehicles meeting head-on) — and whatever still forms is
  resolved and counted: read both for your layout; 0 and 0 is the aim. A vehicle waiting where its task ended for a
  charger is driven past like an idle one; `wait_max` is the longest any vehicle waited — the figure that tells a
  floor that has stopped from a busy one.
- A group of nodes that holds at most so many vehicles — a one-lane bridge, a narrow aisle — is a [traffic zone](../../Assets/Docs/Traffic_Zones.md).
- A team can be slower when loaded (*Speed When Loaded*, `speedLoaded`; 0 = the same) and take time to turn on the
  spot at a node (*Turn Time per 90°*, `turnTime`, traffic control only).
- **Members on one rail** (*Use Rail*: an axis, a gap, the rail's ends; each member's zone): cranes or shuttles that
  share a rail keep their order and the gap and never pass (`ZONE_WAIT` while one waits for another). *Lane Key*
  (`rail.laneKey`, empty by default) names a member property, e.g. `level`: members with different values run on
  separate tracks of the same rail and pass freely (the level shuttles of one aisle); give each request a requirement on
  the same property (`level == lane.level`) so a member works only on its own level.
- ⚠ A member's utilisation counts held and waiting time as busy; an operator held by a stopped station stays busy.
- ⚠ A station takes its part first, then waits for its operator: with a scarce shared operator the wait shows as the
  station's **WAITING_FOR_RESOURCE** share (`state:WAITING_FOR_RESOURCE`, with the part inside), not as a queue in the
  buffer in front of it — that buffer stays short and its statistics say little about the real wait. On a Multi-Server, *Before The Part*
  (`processBy.acquireBeforeEntry`) makes the part wait in the buffer until its operator is there. With *Transport by* the part waits upstream until it is loaded.

## Lists

A **list** (`SimList`) holds entries — items advertised by the element that holds them, or values pushed by reactions —
and serves **pulls** by query (`field op value;…|order[ desc]`).

- An element that **pushes to a list** keeps its item (shown BLOCKED) until a puller takes it; a puller takes the best
  entry it can accept now, or waits for one (a back-order served as soon as a matching entry arrives).
- Fields: `age`, `pushTime`, the item's labels, calculated fields; `item.x` (`item.type`, `item.priority`…) and `origin.x` (`origin.name`…).
- ⚠ Values pushed by reactions are never pulled into elements: they are tokens (orders, counters) for reactions and
  statistics.
- An element that pulls from a list must not also have ordinary input connections.

## Signals and reactions

A **reaction** listens to a **signal** — of elements (`ItemEntered`, `ItemExited`, `ProcessStarted`, `ProcessEnded`,
`ItemReady` (only a Delay), `ItemBlocked`, `WaitTimedOut` (a *Max Wait* is over), `Indexed`, `StateChanged`, `Stopped`, `Resumed`), of a lane's photo-eyes (`EyeBlocked`, `EyeCleared`, `EyeJammed`), of a
team's members (`Loading`, `Unloading`), of a tank or a flow (`LevelReached`, `Full`, `Empty`, `RateChanged`), of another reaction (`Message`) or of the clock (`RunStarted`, `Every`,
`AtTime`, `AtTimes` — a list of times, e.g. the carrier cut-offs) — and, if its condition holds, runs its
**actions**: `SetItemLabel`, `SetElementProperty`, `Stop` (for a time, or until a `Resume`; also members of a team),
`Resume` (only its group's stops), `PushToList`, `Release` (a Queue released on command; or a Stacker's open stacks, even partial — all of them, or the one
on a position), `Retry`, `SendMessage`, `WaitForSignal` (the actions after it wait), `Hold` / `ReleaseHold` (an element or a member stays where it is), `SetRate` / `SetFractions` / `Bypass` (of what flows), `SetItemLook` (the item's
colour / scale / look variant — a material of its model, by name or by a label — in the 3D view only; results
unchanged), `SetItemModel` (the item's 3D model swapped, or a library model shown inside it — a carton in a tote —;
view only too), and the timed **visual actions** `MoveItem`, `TurnItem`, `AnimatePart`, `AttachItem`, `DetachItem`,
`ShowPart`, `HidePart`, `Effect` (the picture only: a reaction is either view only or a model reaction, and a view-only
one schedules nothing). Each action can have its own *only if*.

- Delivery `NextEvent` (default: right after the step that raised the signal; the condition is evaluated then) or
  `Immediate` (inside it). Reactions on one signal run in build (Hierarchy) order.
- ⚠ An `Every` reaction is a pending event, so a stalled model is not detected until the horizon — unless the end
  condition `StopWhenNoProgressFor` is set (see *The end of a run*).
- Guide: [`Assets/Docs/Signals_And_Reactions.md`](../../Assets/Docs/Signals_And_Reactions.md).

## Random numbers and reproducibility

- Every random draw comes from a stream of its own, keyed by **the element's name and the purpose** (`Srv/delay`,
  `Src/interArrival`, `Srv/routing`, `<downtime>:<target>`…), derived from the model seed. Adding or removing other
  elements does not change an element's draws; ⚠ **renaming it does**.
- The same seed gives the same replication. Replications use the seeds `seed`, `seed + 1`, …; scenarios of a study use
  the same seeds (common random numbers).
- Each random expression has a stream of its own too, by its field (`Srv/routing`, `Srv/entryLabel:x`): changing one leaves the draws of the others as they were.
- Another **version** of SimuLean may give other numbers for the same seed: its [notes](../../CHANGELOG.md) say when.
- An unseeded run draws a fresh seed and records it (`RunInfo.Seed`).
