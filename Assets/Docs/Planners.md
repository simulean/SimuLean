# Planners — your own method decides the work of a team

A **planner** decides, for a team of vehicles, robots or people, who does which task and in which order. It is a program
of yours: a heuristic, or an optimisation model with any solver behind it. SimuLean tells it the state of the team, gives
the work as it says and measures what came of it, so your method is compared with the team's own rules on the same model
and the same random numbers.

The tutorial *Connect a Planner* (*SimuLean ▸ Tutorials*) connects the one that is included and compares it with a simple rule.

## Do I need one?

Start at the top; go down only when the row above is not enough.

| What you want | Use |
|---|---|
| each task to the nearest free vehicle | *Assignment* = Task First, *Resource Order* `\|distance` |
| each free vehicle to its nearest task | *Assignment* = Resource First, *Request Order* `\|distance`. Often the one to beat when many tasks wait |
| the free vehicles and the waiting tasks matched at once, with the least distance | *Assignment* = Batch, with a *Batch Period* |
| the same matching with a score of your own (urgency, type…) | an *Assignment Rule* ([`Choice_Rules.md`](Choice_Rules.md)) |
| to count on the vehicles that are about to be free, keep a task for later, or order several tasks | a **planner** |
| several loads per trip, with a simple rule | the team's *Capacity* and *Rounds* ([`Resource_Primitives.md`](Resource_Primitives.md)) |
| to choose which loads go together, on which vehicle and in what order it stops | a **planner** that makes rounds: `SavingsRounds` is included |
| the best number of vehicles, period or weights | the Optimizer or a study, with any of the above |

A planner is not better for being central. With few tasks waiting there is little to decide, and it waits for the period
before it answers.

## The first one, in Python

You need Python 3.8 or later ([python.org](https://www.python.org)); the example needs nothing else.

1. Window *SimuLean ▸ Settings ▸ Planners ▸ Create an Example in Python…*: choose where to keep it. A small planner that
   already works is written there, with the package it needs (`simulean_planner.py`) beside it.
2. In the form that opens, choose the **Program**: the `python.exe` of your computer (in a terminal,
   `python -c "import sys; print(sys.executable)"` tells where it is; if Windows does not
   know `python`, the same with `py`). The script is already in the arguments.
3. *Register and Test*. SimuLean starts it, asks it to plan a small example and says whether the answer is valid, how long
   it took and which parameters it has.
4. In the *Resource Team*: *Assignment* = Batch, a *Batch Period* (how often it plans; 0 = at every change, which gives the shortest
   waits and the most plans), *Planner* = its name, and a *Longest Wait*: how
   long it may leave a task out before the team gives it by itself. Both are in seconds in a team with *Units* = Physical, whatever the unit of the model.
5. Run. In Play the team's inspector shows the last plan.

Then open the script and change the function. SimuLean notices that the file changed: there is nothing to register again.
(Any file named in the arguments counts as its source, and a change starts the program again before the next run. If it writes a log or its state,
name the folder in the arguments, not the file.)
What the function is given, a MILP explained line by line and how to try it without SimuLean are in
`Tools/Planner/README.md`. Any language works: the messages are there too.

**A registered program runs with your permissions**, as any program you open: read a planner written by somebody else
before registering it. A model only names its planner, so opening a model never starts a program you did not register; on
another computer, register there the one it names.

## Looking ahead

A planner may also be told of work **before it is ready**: a job that has started in a station, a load that a crane is
bringing to a queue, one that is being taken out of a storage. Then a vehicle can be there when the load is. In Python,
`serve(…, reads=["announced"])` and `state.announced` (`Tools/Planner/README.md`); in C#, `IPlannerReads`.

- The included planners do not look ahead: they count on the vehicles about to be free, not on the work about to be ready. `Tools/Planner/examples/milp_ahead.py`
  does. `simulean_rule_show` says what a planner of the project reads.
- It is told by the element the vehicles collect from: a station that this team empties, or a queue or storage to which a crane or another vehicle brings the load. Not a
  station that passes its loads to a queue by itself.
- A free vehicle whose first task is not ready **goes where it starts and waits there**, free: any other work can take it.
- It waits until the plan says, and never longer than the *Longest Wait* after the time first expected. Then the planner
  is asked again and the vehicle takes the next task of its list that is ready.
- The times are expected ones: a station's by the mean of its process. A job that ends late makes the vehicle wait.
- *Announcement Error* of the team makes the times it is told wrong on purpose (0.3 = off by about 30 % of the time to go), to
  see how much of the gain is left with the information a real plant has.
- Not told: loads a list holds, the returns of a picking station, work of a team on a rail or for several
  members at once, and anything whose time is not known when it starts.

It may also ask for the planned stops of each member (shifts, breaks; never a failure), its battery, and the loads that are
ready and have no room where they go.

In a team under traffic control it may ask for **the network and its traffic** (`"traffic"`, `state.traffic`): the tracks with
their lengths, speed limits and capacities, the closed crossings, the zones, and where each vehicle is and which way it goes, those of the
other teams included. It also says how long vehicles wait lately before each track, each way, to tell where a jam is. It is the situation when the planner is asked.

Such a planner may also choose **the way of each vehicle**: to the start of its task, and from there to its end with the load.
A way that is not said is the team's own: the shortest, or the fastest with *Route By* = Time. One that has no track somewhere, passes a node twice, or does not go from where the
vehicle is to where its task is, stops the run with a message that names it. In a team that re-routes, the way round a closed crossing goes first. What
is chosen counts when the vehicle sets out: if its move is another by then (the destination was changed, for instance) it takes the
team's own way, and `simulean_diagnose` counts it (`waysTaken`, `waysNotTaken`).

It may also **change the way of a vehicle that is on the move** (`ways` in `Plan`), empty or loaded, to the same place. The vehicle takes
the new way from its next node on, or at once if it is waiting at one, and only when it can go on without waiting: until then it keeps its
own, and once it is off the new way that one is forgotten (`waysNotTaken`). A way whose next step meets a closed crossing waits like that too. With a *Plan Latency*, a change is only for the trip the vehicle was on when the planner was asked. The planner is asked when there is work to give, so it is also then that it can change
ways.

`Tools/Planner/examples/quiet_ways.py` is an example: it keeps clear of the tracks that others are about to use. It pays on a full
floor with several ways of about the same length; where there is only one good way, it changes nothing. To see the ways, add a
*Vehicle Ways* to the scene (*Settings ▸ Run-time views*) and press **Y** in Play.

Deadlock avoidance looks at the way each vehicle has, whoever chose it. With many vehicles on very long ways it may find no
order for some entries: they are made and counted (`uncertified_entries`), as on any floor that is too full.

## Rounds: several loads per trip

In a team with a **Capacity** a planner may give a vehicle a round: which loads go together and the order of the stops. A vehicle
may pick up at several places, and between two deliveries. Each load says how much room it takes (*Load Size*), when it is due
(*Due Time*) and from when its destination takes it (*Not Before*).

**`SavingsRounds`** is included and needs nothing installed: in the team, *Assignment* = Batch, *Planner* = `SavingsRounds`, a *Longest Wait*
well above the time a round takes, and a *Batch Period* (0 = it plans at every change; a few minutes let orders gather). It joins the trips that
save most driving and then moves loads about while that helps. What it looks for is the least of driving time + 10 × the time late + 0.1 × the time
until each delivery; *Planner Parameters* change those weights:

| Parameter | |
|---|---|
| `LateWeight` (10) | what a unit of time late counts, for each load, against one of driving |
| `WaitWeight` (0.1) | what a unit of time until the delivery counts: higher sends more vehicles sooner, lower fills them more |
| `GoEarly` (false) | a vehicle leaves at once, also to wait at a place that does not take its load yet (*Not Before*) |
| `MostLoads` (40, at most 100) | the most loads it plans at once, the first in the team's order. A question takes thousandths of a second with 40 loads of which few fit together; a second with 100 in one vehicle |

The time it takes grows fast with the fleet too: a day of 24 h with work for 40 % of the time takes half a second with 10 vehicles, 3 s with 20, half a
minute with 40 and some ten minutes with 100, planning at every change. A *Batch Period* of a minute halves it. It gives out no more than `MostLoads` each time, so with
many vehicles and a long period loads are left waiting that somebody could take: raise it or shorten the period.

A vehicle does not leave to wait at a closed door: the round is kept until it is time to go, and a load that would hold up the others for longer than a
trip of its own takes is left for later, unless it would be late then. It counts with the drive to its parking node, with a planned stop (it goes before it if it would miss the time) and with
the *Plan Latency*; not with a failure, which nobody knows of. `GoEarly` leaves that margin. The *Longest Wait* has to be longer than that, or the team sends it by itself. The team's own rules, without
a planner, send what waits at once: to hold an order back there, let it wait before the queue it is collected from (a Delay until it is time).

It looks at how much time the loads are late in all, not at how many are: two loads one minute late cost less than one five minutes late. So `late_done` may come out higher than
with a simple rule while `tardiness_avg` is lower: compare both. With short due times a long *Batch Period* costs too: an order waits for it before anybody sets off.

It does not look at priorities: give what is urgent an early due time. In thousands of small cases (up to six loads) tried by brute force it found the best in 95 %, was
0.3 % above it on average, and more than 10 % above it in one of a hundred; the worst were nearly three times the best. It is a quick rule, not an exact one: for a few loads that
matter much, `milp_rounds.py` is.

Compare it with one load per trip and with the team's own *Rounds* on the same orders (`late_done`, `distance_empty`, `distance_loaded`, `round_loads_avg`). The simple
rule takes what waits and drives to the nearest; a planner also looks at who is due and which vehicle is about to be free. Where
nearly all goes from one place to few others, there is little to gain.

**An example.** `Assets/SimuLean.Packs/Roads/Scenes/Shop_Rounds.unity`: one warehouse, fifteen shops in five towns that open at 9:00, four lorries of
32 pallets and 62 orders a day of 4 to 12 pallets, each due in two and a half hours. The same 200 days for all:

| Who makes the rounds | Late | km a day | Lorries at work | Orders a round |
|---|---|---|---|---|
| nobody: one order per trip | 76.1 ± 2.2 % | 1778 ± 33 | 3.8 | 1 |
| the team's *Rounds* = SamePickUp | 19.6 ± 1.9 % | 904 ± 9 | 3.7 | 3.1 |
| the same, waiting up to 40 min to fill (*Fill Wait*) | 11.6 ± 1.5 % | 786 ± 12 | 3.4 | 4.1 |
| `SavingsRounds` (the scene as it comes) | 0.5 ± 0.4 % | 883 ± 11 | 3.0 | 2.6 |

Carrying several orders is most of the gain, and the simple rule already has it. The planner adds the time: it sends a lorry less full when an
order would be late, so it does not drive least. It sends nobody to wait at a shop before it opens, either.
With five lorries the rule that waits is still at 3.5 %: here the planner is worth more than one lorry. With three,
nobody copes (16 % late with the planner, 48 % with the rule that waits). The four ways are named scenarios of the scene: compare them in the
*Experiment* page of the runtime interface.

- With a planner the team's *Rounds* and *Max Detour* are not used, and its *Drop Order* only in the rounds that the team makes by itself (after the *Longest Wait*): `SavingsRounds` does not know that what was loaded last has to come off first. A planner that does not read rounds carries one load per trip.
- What the team gives by itself after the *Longest Wait* takes along the loads that wait at the same place, nearest drop first. It is the
  simple rule: with a *Longest Wait* shorter than the work needs, most of the result is the team's (`served_outside_plan`), not the planner's.
- A load that has been delivered is over for the planner, though its vehicle goes on with the others.
- A round is not changed once it has loaded something. Before that, an urgent order can take the vehicle, and its loads wait again.
- Loads that always go alone, with a planner too: see [`Resource_Primitives.md`](Resource_Primitives.md).
- A planner of yours may leave work out until later and say when to be asked again (`AskAgainAt`; in Python `Plan(…, ask_again_at=…)`): else it is asked only when
  something happens.
- In Python: `reads=["rounds"]` and `Round` (`Tools/Planner/README.md`). `examples/milp_rounds.py` gives the exact answer for a few loads.

## A plan that takes time

*Plan Latency* is the simulated time between asking for a plan and following it: what your method would take in the real
plant. Meanwhile the vehicles follow the plan before, and what they start by then is not the new plan's to change. It is
not the real time the program takes on your computer, during which the simulated time stands still. One plan is awaited at
a time: if your planner is also told of work before it is ready, each such notice asks for a plan, and what is asked for just
after waits for the next one. It takes effect exactly when its time is over, also between two times of the *Batch Period*; with vehicles free then, the
planner is asked again at once.
Keep the *Longest Wait* above twice the *Plan Latency*: a task may have to wait for the plan being made and for the next one. The results say so when tasks were
given by the team because the plan came too late.

## In C#

A class that implements `SimuLean.Planning.IFleetPlanner`, in `Assets/SimuLean.UserLogic`. It appears in the list by itself
and goes with the project to every computer. Its public fields marked `[RuleParameter]` are its parameters. `OptimalAssignment`
is the team's batch written that way: a planner that does not improve on it brings nothing.

## Parameters

*Planner Parameters* of the team (name, value). One that is not listed keeps the planner's own value; one that the planner
does not have is an error. Numbers and yes / no can be varied by a study or the optimiser
(`team:<Team>.plannerParameters.<name>`): those of a class once the team of the model names it, those of a program once they are in the list with a value.

## Is it worth it?

- Compare it in a study with the factor `team:<Team>.planner`: its name, and an empty level for the batch by itself. The
  replications use the same random numbers for both.
- Compare it also with the two rules at the top of the table. Each is a scenario that changes the assignment and its order
  together: give the team two *Named Orders*, `Nearest` = `|distance` and `Oldest` (empty), and use
  `assignment = ResourceFirst` with `requestOrderName = Nearest`, or `assignment = TaskFirst` with
  `requestOrderName = Oldest` and `resourceOrderName = Nearest`. With the planner, `requestOrderName = Oldest`: only
  Resource First can order the tasks by distance.
- Look at the wait **and** the empty distance per task: a planner may save travel by making the tasks wait.
- `plans` and `served_outside_plan` count its plans and the tasks given outside them: because they waited longer than the
  *Longest Wait*, or because it had no plan. With many of these the result is the team's, not the planner's.
- `plan_changes` counts the tasks a plan gave to another member than the plan before, and `prediction_error_avg` how far from
  the time expected the tasks end: when it is large (traffic, very variable times), long plans are worth little.
- **Late work.** With a *Due Time* in the element's *Transport* or *Process* block (`transportBy.dueTime = now() + 600`, or a label of
  the item) your planner is told it (`due`), and the team counts `due_done`, `late_done`, `tardiness_avg` and
  `tardiness_max`, and `late_open` for what is overdue and has not ended, with a planner or without one. Compare it then also with the rule that serves first what is due first:
  a *Named Order* `|dueTime`.
- The *Planners* sheet of the results says which planner each run used, its version, a fingerprint of its files and the
  real seconds the run waited for it. Those seconds never change a result: the simulated time stands still meanwhile.
- `simulean_diagnose` marks a task that waits because the planner left it for later (`heldBy`), and the vehicles with no way to the work that waits. `planner.lastPlan` is the last plan: when it was made and, by vehicle, its next steps in order. When the planner's last answer was that it had no plan, `noPlanAt` says when.
- **In the HUD**, a click on the team in the *Teams* panel shows the same in its drawer (*Plan*), without what is over; a click on a load that the planner keeps says *Kept for later*. *Destination opens* tells when the destination of a waiting load starts to take it: a time, not the reason why it waits.

**An example where it is.** `Assets/SimuLean.Packs/Roads/Scenes/Europe_Stores.unity`: twelve lorries carry orders between the stores of
twelve cities, 1080 km on average, each promised in two days. Twenty months with the same orders for all:

| Who decides | Late | km empty per order | Lorries at work |
|---|---|---|---|
| each order to the nearest free lorry (the scene as it comes) | 21.8 ± 10.1 % | 829 ± 52 | 88 % |
| each free lorry to its nearest order | 9.1 ± 1.1 % | 820 ± 23 | 88 % |
| Batch, every 2 h | 20.1 ± 9.0 % | 744 ± 42 | 84 % |
| the planner `milp_order.py` | 2.6 ± 0.9 % | 379 ± 19 | 69 % |

It pays here because a trip takes many hours: often a lorry that is about to be free is much nearer than any that is free now, and only the
planner counts on it. Where the trips are short, or little work waits, the rules do as well. To see it, register
`Tools/Planner/examples/milp_order.py` as `milp_order` and, in the team *Lorries*, set *Assignment* = Batch and *Planner* = `milp_order`; its
parameters (four orders per plan) and the *Longest Wait* are already there. A month takes about half a minute.

## How long will it take?

Real time of a run ≈ the simulation + plans × seconds per plan. Eight hours planned every minute are 480 plans: with
half a second each, four minutes. To shorten it: a longer period, fewer tasks per plan, a solver limited by nodes. Never
limit the solver by seconds: the result would depend on the speed of the computer.

In Play the view stops while a slow planner computes: use a run without the scene. If your solver has a licence for one
process, register it with *Processes at once* = 1.

## If it fails

The run ends and says why: the time, the team, the planner and the last lines it wrote. Nothing replaces it in silence.
The messages: [`docs/agents/errors.md`](../../docs/agents/errors.md). An exported player runs on other
people's computers, which do not have your program: give it a planner in C#.
