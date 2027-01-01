# Resource rules: several teams, room downstream, operators before the part

How a station or a team takes its people and vehicles: several teams, room downstream, a limit on a wait, who chooses, several loads per trip. Each is off by default: a model that does not set them runs as
before. The architecture is in `docs/architecture.md` §3.17.

## 1. Resources from several teams, all at once or in order

A job may need members of more than one team — a crane and a driver, a welder and a fitter of another crew.

- **A requirement's team.** In the element's *Process* block (or a setup crew, a downtime's *Repair by*), each row of
  *Requirements* has a **Team** field. Empty = the block's team. The block's team may stay empty when every requirement
  names its own (a crane of the cranes' team and a driver of the drivers' team); a requirement without a team then has no
  team to take from, and the build stops with a message saying to set the block's team or the requirement's. Key: `processBy.requirements[j].team`
  (the team's id; `count`, `query`, `label` beside it).
- **Acquire** (`processBy.acquire`, `setup.setupBy.acquire`, `repairBy.acquire`):
  - **All At Once** (default): the job gets its members only when every requirement can be met at the same moment,
    across teams. Nothing is held while one is missing.
  - **In Order**: the requirements are taken one by one, in list order. The members already granted walk to the station
    and wait there, **HELD**, while the next one is waited for. Use it when the first resource must be committed first:
    a crane booked, then a driver from the pool.
- **Priority and preemption** are the block's: each team is asked with the job's priority and mode. The priority is a
  property of the request: the team's *Request Order* decides whether its queue uses it (a priority rule), otherwise the
  requests are served in their order; preemption uses it always. A member that waits HELD for the others can be taken by
  work of higher priority; the job then asks for that requirement again.
- **Statistics:** each team's request waits are its own (`team:<id>.request_wait_avg`); the time HELD counts in the
  member's utilisation and `state:HELD`, and the team's `state:HELD` is its members' mean (`team:<id>.state:HELD`,
  also as a time series for charts).
- **Assembly Station:** a task may have its own *Requirements* (field `tasks[i].requirements`, key
  `tasks[i].processBy.requirements`) and its own *Resource Settings* (key `tasks[i].processBy.*`: priority, preemption,
  preemptable, acquisition order, max wait and action). Such a task asks them instead of the station's; the station's
  Process block gives what the task does not set (default team, priority, preemption, release, acquire). Its people work at the
  station's *Location*, or at the task's own node (*At*).
  *Loads* (key `tasks[i].loads`, column `loads` of the *Tasks Table*: `crane:40:0.1`) are for equipment that several tasks share: the team, how many
  loads and the time of each. The task's people stay for the whole work, the equipment comes for one load at a time and is free between two. With 4
  loads the work waits at its start and at each quarter until the next one is there; each is asked for one ahead. A stop of the equipment delays its
  load, a stop of the station does not stop a load on its way. A load has the priority and the preemption of its
  task's requests, else of the station's; only its priority can be set apart. Use a team apart from the crews: they stay while they
  wait for a load, so tasks whose crews hold the equipment could wait for each other for ever (a warning says it).
- **Not for transport:** a *Transport* block takes all its carriers from its team (a requirement of another team fails
  the build).

**The risk of In Order — hold-and-wait.** Two stations that take the same two teams in opposite orders can each hold
what the other waits for. The run reports it: the deadlock check at the idle point, the end condition *Stop When No
Progress For*, and `simulean_diagnose` (the stations WAITING_FOR_RESOURCE, the pending requests, the members HELD).
Order the requirements the same way everywhere, or use All At Once.

## 2. Reserve room downstream before a job

**Reserve Exit** (`reserveExit`, on the Multi-Server, Combiner, Picking Station, Delay and Storage System): a job starts — before its setup,
its resources and its process — only when a place at the next element can be promised. Until then the job waits,
its item inside, the slot **BLOCKED**, no resource asked. The place stays the item's until it enters, so the item never
waits blocked after its process. Example: a bed keeps its node until a bed downstream is free. On a **Delay** an item's
delay starts only once its place is reserved: it waits at the start (the Delay BLOCKED when nothing else runs) — a
swap into a station place that starts only when the place is free, so the next tote is never drawn on top of the one
being picked. The items waiting start oldest first, each as soon as its own place can be reserved.

- **Which destination:** a routing by rule (Expression, Probability) is evaluated when the job starts and kept — the job
  waits for room *there*. Any other routing chooses among the next elements with room.
- **Every link honours it:** a reserved place is not taken by another origin, even through a plain connection.
- **Carried or walking items:** the transport (or walk) takes over the same reservation; it is counted once.
- **Several slots** reserve one place each.
- **On a Storage System** a retrieval (or a pass-through release) starts only with a place reserved where its routing
  sends the load, and the storage's carrier takes it straight to that element (e.g. the out-buffer of its level).
  A load called from a storage that publishes to a list (*Publish To*) waits the same way, with its caller's name
  written on it (*Caller Label*, default `dest`) for the routing further on to send it there.
- **Not** behind a list or a milk run (no destination is known when the job starts).

## 3. Secure the process resources before taking the part

**Before The Part** (`processBy.acquireBeforeEntry`, in the Process block of the **Multi-Server**): the station secures its
resources first and takes an item only once they are at the station (walked in). The part waits upstream meanwhile, so
the buffer in front shows the real wait and the station is never WAITING_FOR_RESOURCE with a part inside. Two steps:

1. **The request:** when an item cannot be sent anywhere, the station it could go to checks that it would take it — its
   admission, a free slot, with *Reserve Exit* a place downstream — and only then asks for its resources. Nothing is asked
   for an item the station refuses, nor for one that went elsewhere. Each waiting item asks for its own, as many as the
   station has free places: with four places and four operators, four waiting parts bring the four at once.
   A part behind others asks only if those could enter there too, and people no waiting part needs any more go free — all
   but the first, who waits for the next part. A part that walks or is carried in sets off when its own people are there.
2. **The entry:** the grant is for **the next item that enters**. Its entry ends the wait (and its *Max Wait*). The members
   wait HELD until the work starts — and HELD while a setup crew of its own sets up. They are not preempted while they wait.

- **Setups:** a setup crew of its own comes after the part, and can be preempted as usual. With *Keep For Process*, the
  secured members set up.
- **Only the Multi-Server.** The build refuses it on other stations, with *On Timeout = Reroute* (the wait comes before the
  part: no item to send) and on a station that pulls from a list.

## 4. A limit on any wait: Max Wait

A wait may carry a **Max Wait**: a time, or an expression over the item and the element evaluated when the wait starts
(`uniform(5, 10)`, `item.priority > 1 ? 2 : 8`); empty or 0 = no limit (the default). **On Timeout** says what happens then:

- **Keep Waiting** (default) — only record it;
- **Give Up** — cancel the wait and release everything held for it;
- **Reroute** — items only: the item leaves by the **Timeout Target**.

Whatever the action, a timeout is **counted** (`timeouts`, and per kind `timeouts:resource`, `timeouts:queue`,
`timeouts:list_pull`, only on elements with a limit) and raises the signal **Wait Timed Out**, so a reaction can do anything
else (`signal.kind`, `signal.waited`, `signal.action` in its expressions; the item if any).

| Where | Fields / keys | Give Up | Reroute |
|---|---|---|---|
| A job waiting for its resources — the Process block, a Setup crew, a downtime's Repair crew, an Assembly Station's tasks | *Max Wait*, *On Timeout* (`processBy.maxWait` / `.onTimeout`, `setup.setupBy.…`, `repairBy.…`) | the members already granted (held **in order**, secured **before the part**) go free; the job **asks again** behind the others — before the part: dropped, asked again at the next offer | Multi-Server process only: the item leaves **unprocessed** by *Timeout Target* (`processBy.timeoutTarget`) |
| An item waiting in a **Queue** (reneging) | *Max wait*, *On timeout*, *Timeout target* (`maxWait`, `onTimeout`, `timeoutTarget`) | as Reroute (an item holds nothing; it is never destroyed) | to the target (a Sink = a lost customer) |
| An element waiting for a **list** entry | the list block's *Max Wait* (`pullMaxWait`) | — | — |

- **The wait** of a job runs from its request until every requirement is granted (walking not included) — with *Before
  The Part*, until a part enters; an item's, from its entry into the queue until it leaves; a puller's, from its pull to
  a match.
- **Why:** a station secures its operator before the part, but the part goes elsewhere — the operator
  would wait HELD for ever. *Max Wait* 5, *Give Up*: after 5 the operator is free for the other stations.
- **In order:** a crane held while the driver is waited for is released on *Give Up*: the station that needs the crane
  gets it, and the job asks again (a deadlock of two uses in opposite orders breaks).
- **A full timeout target:** the item keeps its place in the line and leaves by whichever comes first — its normal turn,
  or room at the target. A stopped queue or target holds it until the stop ends.
- **Not covered:** transport (an item waiting for its carrier: use the queue's *Keep Waiting*), the milk run (its own
  ready / load timeouts), the accumulation lane (no exit from the middle), the Agenda (the wait is the booking), list
  pushes (a list never refuses). A Queue's Reroute needs plain *Next Elements*, not a list or a transport team.

## 5. Named request orders: compare dispatch rules in a study

A team's **Named Orders** (`namedOrders`: a name and a query, e.g. `Urgent = |priority desc`, `Oldest = |oldestItemTime`,
`Nearest = |origin.distance`) and its **Request Order Name** (`requestOrder = Urgent`) make the dispatch rule a choice:
the Experimenter and the optimiser offer `team:Welders.requestOrder` with the names as its levels
(`factors = team:Welders.requestOrder=Urgent|Oldest`). A request order written in place (`|priority desc`) still works but
is not offered. A key may be a formula over the request: `Weighted = |priority * 10 + age desc`,
`Late = |dueTime - now()`, where a request without a due time comes last ([Expressions](Expressions.md)). A name that is none of the named orders fails the build, listing them.

## 6. Who chooses: task first, resource first or a batch (fleet allocation)

A team's **Assignment** (`assignment`) says who chooses when members are free and requests wait:

- **Task First** (default): each request, oldest first (or by the request order), takes the best free member by the
  member order — with `resourceOrder = |distance`, *the nearest free vehicle per task*.
- **Resource First**: each freed member takes the best waiting request by the request order, read for that member: the
  request field `distance` is measured from it, so `requestOrder = |distance` is *the nearest task first*. Only this mode
  may order the requests by `distance` (the others have no member to measure from, and refuse it at the build).
- **Batch**: the free members and the waiting single-member requests are matched at once, with the least total distance
  (the Hungarian method: the most pairs, then the least total; ties by request order and member order, so a seeded run
  is reproducible). The batch takes as many waiting requests as there are free members, in request order: it decides
  who goes where, never which requests wait. **Batch Period** (`batchPeriod`) collects requests for that long — they
  wait for the next multiple of the period — so the matching has a choice; at 0 a batch is solved at every request or
  freed member and rarely differs from Task First (a planner, which also counts on the busy members, is then asked at every
  change). **Assignment Rule** (`assignmentRule`, see `Choice_Rules.md`) scores
  each pair instead of the distance.
- **A planner of your own** (`planner`, with Batch, instead of an assignment rule): a heuristic or an
  optimisation model that decides the batch. It sees more than the batch does — all the waiting requests, and when and
  where the busy members will be free — and may keep a task for later. It is a C# class (`IFleetPlanner`, in
  `Assets/SimuLean.UserLogic`) or a program of your computer, in Python for instance, with any solver behind it
  ([`Planners.md`](Planners.md): when you need one, and the first one step by step). **Longest Wait** (`longestWait`,
  required) is how long it may leave a task out before the team gives it by itself; **Planner Parameters** are its own.
  **Plan Latency** (`planLatency`) is the simulated time a plan takes to be followed, and **Announcement Error**
  (`announcementError`) how wrong the times are that a planner is told of work before it is ready.
  In Play mode the inspector shows its last plan. If it fails, the run ends and says why. To know what it is worth,
  compare it with none: `team:Fleet.planner` is a study factor (an empty level = the batch by itself). Look at
  `plans` and `served_outside_plan` of the team with the result: tasks given outside the plan (waiting for too long, also because nobody was free, or no
  plan at that moment) are the team's decision, not the planner's. The exported results have a *Planners* sheet: which
  planner each run used, its version, a fingerprint of its files and the real time spent waiting for its plans.

**Due times.** *Due Time* of a use (`transportBy.dueTime`, `processBy.dueTime`): when the work of an item should have ended, in model
time, as an expression (`due`, `now() + 600`). The request order `|dueTime` serves first what is due first, and the team
reports `due_done`, `late_done`, `tardiness_avg` and `tardiness_max`: a transport ends when it delivers, a job when its
process ends. Work that has not ended when the run does is not in them: `late_open` is how much of it is past its due time. It is a time of the
run, not a time allowed: `now() + 600`, not `600`. A run in which nearly all the work was due before it could be done says so at its end, and so does one
that ends before a place opens (`transportBy.notBefore`).

**Several loads per trip.** Give the team a **Capacity** (`capacity`: how much a member carries, in the unit you like: boxes, pallets,
kilos) and the sending element's transport a **Load Size** (`transportBy.loadSize`, an expression over the item, `item.kilos`, above 0; empty = 1).
**Rounds** (`rounds`) says which loads go together:

- **None** (default): one load per trip.
- **Same Pick Up**: with the load it is given, the member takes the others that wait at the same place, in request order, while they
  fit. A load that does not fit is passed over for the next one that does.
- **Any Pick Up**: it then goes on to the other pick-ups, the nearest first, until it is full or nothing else waits. It delivers nothing until then: where the same
  places send and receive, a *Max Detour* (below) lets it deliver on its way, and without one *Same Pick Up* may be better.

**Drop Order** (`dropOrder`) says how it delivers: **Nearest** (default), the nearest place first, then the nearest to that one — a simple rule,
not the shortest tour; **As Loaded**, in the order they were loaded (first of all what is for the place where it stands); **Last Loaded First**, for a vehicle where only what is at the door
comes out. The first two put down together what goes to the same place (*Nearest*, first what its
destination takes first; *As Loaded* in its order, also behind one that waits for its opening); the last does not, when something is in between. At each pick-up it looks again, so a load
that got ready on the way goes too; once it sets off to deliver, the round does not change, unless it has a **Max Detour** (below). **Fill Wait** (`fillWait`) lets a
member that is not full wait at its last pick-up for more, once in a round; with **Wait At Each Pick Up** (`waitAtEachPickUp`, *Any Pick Up*) it waits up to that long at each place it loads at,
as long as it has room, and then goes on to the place of the first request in the team's order; what waits elsewhere is meanwhile free for
another member. The wait is one: it is set when the member first waits, and what arrives does not make it longer. Without it, a member of *Any Pick Up* keeps for itself, at its
first pick-up, all that fits in it wherever it is. Requests of the same instant are served in the order in which they are made, which nothing in the model fixes: if it
matters, give them a priority. **One Drop** (`oneDrop`) keeps a round to one destination (a
lift that serves one level per trip). A round is one task of the member; each load is a request served (`served` counts it when it is given,
not when it is delivered). With *Assignment* = Batch a round may take along a load just matched to another member, which is matched again at once.
A request that arrives with several members free goes to one that waits to fill up, if it fits there, before a nearer one that is empty: to one that waits
beside it, else to the one that waits longest. An element that offers one load at a time (a lane with slots, a resequencing buffer, a station with one place) offers the
next when the one before is loaded: give the team a short *Fill Wait*, or the member leaves with one.

**Collecting on the way.** With **Max Detour** (`maxDetour`, metres; -1, the default, = off) a member goes on looking for loads while it delivers. When it sets
off and at every stop but the last, it takes from the waiting requests, in request order and wherever they wait, those that fit in the room there is by then and
lengthen the round little enough: the pick-up and the drop go where they add least, and the drops it had keep their order. The allowance is one for
the whole round: 0 = only what is on its way, 200 = up to 200 m more in all, measured to the location of the destination (a slot or lane chosen
in it may add a little). It bounds the distance, not the time: what is aboard also waits for the loading and unloading added, and for a place that is
full or stopped at a stop added. A load that would be better picked up after the next drop is left until then, for whoever comes first (not when that drop is the last). The
*Drop Order* holds for what it collects too; a load whose destination does not take it yet (when it looks, not when it would arrive) is only taken to be the last, and none is put behind one
that waits like that, but one that opens later still. It decides at the stops, not between them, and does not wait to fill up at the places it adds. Too much can be worse than
none, since what is aboard arrives later: compare a few values. Distances are counted when a move ends: one under way at the end of the run is in no figure (the run says how far those trips had come when it is a tenth or more of the team's distance). A team with a planner does not use it: the
planner decides its rounds.

**Not before.** *Not Before* of a transport (`transportBy.notBefore`, model time: `item.opens`): a carrier that comes earlier waits at the
destination (WAITING), with or without rounds. The other end of the window is the *Due Time*: a late one is delivered, and counted as late.

The team reports `rounds`, `round_loads_avg`, `round_fill_avg` and `round_time_avg` (as soon as it has a capacity, also with one load per trip, so the
two ways compare); the moves of a carrier that stays with its load are not counted. Some loads always go alone: those with a travel time of their own (`transportBy.travelTime`), those whose carrier stays
with them (`release = WhenItemLeaves`), from or to an element that rides on a member, those that need several members, and the moves a storage makes between its own lanes (which use
neither *Load Size* nor *Due Time* nor *Not Before*, and are not counted). With a [planner](Planners.md)
this rule and *Max Detour* are not used, and *Drop Order* only for what the team gives by itself: the planner makes the rounds, if it can (`SavingsRounds` does), else every load goes alone. A fixed tour that calls at its stops whatever waits is a *Milk Run*.
In the scene the loads stand on one another, or each on its place when the vehicle's model has them (`Place_1`, `Place_2`…). A member's *View*
(`members[i].view`) is an object already in the scene that the member moves, such as the carriage of a lift's model.
An element whose items are taken from another place than where they are brought (a buffer between a shuttle and a lift) has its *Pickup Location*
(`pickupLocation`). Reference model `store_rounds`: the same store and
stations with two vehicles that take one tote per trip, and with rounds.

Requests for several members (a crew of two, parts over several teams) are served task first in every mode, before the
single-member ones. Each member counts its moves — distance loaded and empty, empty trips — so a study compares the
modes by the empty distance per task (`team:Fleet.assignment = TaskFirst|Batch`).

## Which one?

| The case says… | Use |
|---|---|
| "the crane, then a driver from the pool" | In Order with a requirement of the drivers' team |
| "a crane and a driver together, or nobody" | All At Once (default) with a requirement of the drivers' team |
| "a bed keeps its node until a downstream bed is free" / "do not start what cannot leave" | Reserve Exit |
| "the part is not loaded until the operator is there" | Before The Part |
| "if the driver is not there in 30 min, release the crane" / "the operator stops waiting for a part after 5 min" | Max Wait + Give Up |
| "customers leave after waiting 10 min" | the Queue's Max wait + Reroute to a Sink |
| "the picker at the goods-to-person station picks every line" | the Picking Station's Process team + *Line Resources* (`lineResources`): each line asks the team, holds a member for its turn and pick, releases it after |
| "at most N parts in the rework zone" / "N moves at once" | a token pool: a team of N abstract members (`travel=Abstract`; the Library's *Token Pool* preset) required by the zone's stations, In Order before their own crew — not a counter in reactions |

Reference models `resource_primitives` (the first three) and `max_wait` (queue reneging, an operator released by Give Up);
tests `StandaloneTests/primitivetests`, `StandaloneTests/maxwaittests`. A model with every option at work, which the tests run (open it from the Project window):
`Assets/SimuLean.Unity/Editor/Tests/Scenes/05_Workshop.unity` (its model card gives the numbers: the crane HELD while its
driver comes, the timeouts per kind, the inspection BLOCKED before its process).
