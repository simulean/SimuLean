# SimuLean modelling guide

How SimuLean models behave and how to build common systems with them — for a modeller in the Unity editor and for an
agent working through the `simulean_*` commands (the agent's workflow is in [docs/agents](../agents/workflow.md)).

| | |
|---|---|
| [elements.md](elements.md) | **What each element does exactly**: capacity, order, what happens when it cannot pass an item on, stops, resources, statistics — and the points where it differs from other DES tools |
| [mechanics.md](mechanics.md) | **How a model runs**: push and pull, routing, admission, labels, the end of a run and the warm-up, downtime and calendars, resources, lists, reactions, random numbers |
| [results-and-data.md](results-and-data.md) | **What each statistic means**, how to name it in a study, where data and results are kept, how to reproduce a result |
| [validation.md](validation.md) | **An M/M/1 checked against queueing theory** (the model of the tutorial *Simulation against Theory*) |
| [recipes.md](recipes.md) | **Problem → solution**: keep every order, lost demand, routing by type, priorities, assembly, kits, failures, shifts, operators, vehicles, KPIs, studies |

Further reading: expressions [`Assets/Docs/Expressions.md`](../../Assets/Docs/Expressions.md), downtime and calendars
[`Downtime_And_Calendar.md`](../../Assets/Docs/Downtime_And_Calendar.md), signals and reactions
[`Signals_And_Reactions.md`](../../Assets/Docs/Signals_And_Reactions.md), headless runs and experiments
[`Headless_And_Experiments.md`](../../Assets/Docs/Headless_And_Experiments.md), the engine's design
[`docs/architecture.md`](../architecture.md). All the guides, by topic: [`Assets/Docs/README.md`](../../Assets/Docs/README.md).

## The model in five ideas

1. **Items flow between elements.** A Source creates them, buffers hold them, stations process them, a Sink takes them
   out. Elements are connected by their *Next Elements*; an element offers a finished item to them and the receiver
   accepts or refuses it. A refused item **stays and waits** — nothing is lost, nothing is retried on a timer: the
   receiver calls when it has room.
2. **Items carry labels** (numbers or texts) that routing, admission, process times and statistics read through
   expressions (`item.type`, `item.due`, `age`).
3. **Resources are teams** of task executors — operators, robots, vehicles, cranes — that stations request to process
   (`processBy`) and senders request to carry (`transportBy`), with travel over a network, a matrix or a grid.
4. **Time is calendar time**: downtimes (failures, shifts, maintenance) stop elements — the work in hand pauses or
   finishes — and reactions act on what elements signal (an item entered, a process ended, a state changed).
5. **A run is reproducible and measured**: every element draws from its own random stream; a study runs scenarios ×
   replications with the same seeds and reports each metric as mean ± half-width.

## Your first model

*SimuLean ▸ Tutorials ▸ First Model* makes one with you in about ten minutes: a card in the scene says what to do and ticks each part when it is done. You arrange the windows, place and connect a line with
a queue and a machine, set its time, save it, watch it in Play, read the results of a run and answer a question with a small experiment. *Do it for me* does a step, *Back* shows the steps before to read them again, and *Leave* keeps your place for later. Where a step asks
you to look at something, take your time and press *Next*.
It works in a model of its own.

The other tutorials go on from there, about ten minutes each. *Models ▸ Tutorials* in the SimuLean window has them all by level and shows those you have done. *Start* makes the model with you; *Repeat* does it once more, in a new model; *See it finished* opens the model that the
tutorial ends with, as one of your own, and leaves your place in the tutorial as it was.

| Tutorial | You learn to |
|---|---|
| **Basic** | |
| *First Model* | Build a small line, watch it, and answer a question with an experiment |
| *Simulation against Theory* | Check a queue against its formula, with warm-up and a confidence interval, and see why one run is not an answer |
| *Decisions* | Label the items, route them by their label and let the urgent ones go first |
| **Intermediate** | |
| *Design of Experiments* | Compare two proposals, alone and together, and tell a real difference from luck |
| *Signals and Reactions* | Stop a supply when its buffer is full and start it again when it is drained |
| *Lists* | Let machines choose their work from a shared list, by priority and with a query, and feed an assembly from a list |
| *Shared Resources* | Share a team between two machines, also for a setup, and find out how many people it needs |
| *Setups and Sequencing* | Decide in which order a machine takes its work when each change of colour costs time, and compare the rules by more than one measure |
| *Layouts* | Put the machines of a line in another place, keep both layouts in one model, and compare them in an experiment |
| *Vehicles and Network* | Draw the tracks of a small warehouse, put vehicles on them and find out how many it needs |
| *Input Data* | Read the orders of a day from a file, fit a distribution to measured times, and see what the average hides |
| *Failures and Shifts* | Stop machines with failures and a shift, see what each costs, and protect the line with a buffer |
| **Advanced** | |
| *Roads from a Map* | Bring in the roads of a map file, send lorries over them, and compare the shortest way with the fastest |
| *Connect a Planner* | Let a planner decide the rounds of the vehicles, compare it with a simple rule, and see where one of your own goes |
| *Optimisation* | Put a price on machines and lost orders, search for the best, and check it on other days |

On your own, the way is the same:

1. *SimuLean ▸ New Model…* gives a scene that is ready: the clock with its views, the navigation camera and a 100 × 100 m floor with a 1 m grid.
2. Drag elements from the Library, connect them, and set their *Parameters* in the Inspector ([Building](#building)).
3. *Validate* in the bar of the scene, or *SimuLean ▸ Model Check*, says what is wrong.
4. Press Play to watch it, or *Run Headless* on `SimClock`, the Simulation Clock, to have only the results.
5. Compare alternatives with an Experimenter, or look for the best values with an Optimizer ([Running and comparing](#running-and-comparing)).

## Where things are

The **SimuLean window** (*SimuLean ▸ Open SimuLean*, Ctrl+Shift+L, or its button beside Play):

| Tab | For |
|---|---|
| *Models* | *My models*: yours, those made in a tutorial at the end, and [sending one as a file](#sending-a-model). *Tutorials*. *Examples*: each opens as a copy of your own |
| *Build* | *Library*: the elements and tools to place, and *From a file* (roads, a table). *Model*: what the open model has, and its layouts |
| *Data* | *Tables*: the project's data and where it comes from. *Fit*: a distribution fitted to a sample |
| *Experiments* | The Experimenters and Optimizers of the scene, and the model exported for Python |
| *Results* | What came out: figures, tables, charts, comparisons, report and export |
| *Settings* | The scene, the views while it runs, the project, and the maintenance |

The **SimuLean bar** of the Scene view, beside Unity's along the bottom, has *Place*, *Connect*, *Frame*, *Validate* (the model checked without running; what is wrong opens in *Model Check*) and four menus: *Selection* (align, distribute, connect in order, table, select all of a type), *Links* (which connections are drawn), *Layout* (in a scene with layouts) and *Options* (snap, editing parts). What is done to the whole model — *Set Up Scene*, *Fit Floor to Model*, *Organize Hierarchy* — is in the *SimuLean* menu.
*SimuLean ▸ Modelling Layout* arranges the windows, with the SimuLean window next to the Project browser.

## Building

- The Library is ordered by what a thing is for, the same in the core and in every pack: *Arrivals & exits*, *Queues
  & conveyors*, *Stations*, *Storage*, *Resources & paths*, *Templates* (several elements placed together: a room, a
  whole pathway) and *Visuals* (decoration, shown with the *Visuals* switch) under **Elements**; lists, downtimes,
  logic, data and analysis — what has no place in the layout — under **Tools**. The *GameObject ▸ SimuLean* menu has
  the same folders. The sector packs (*Manufacturing*, *Intralogistics*, *Automotive*, *Healthcare*, *Shipbuilding*, *Ports*, *Airport*, *Roads*)
  are switched on and off at the top; the *Continuous* module's pack is always shown. Each shows everything it holds under its own name.
- The Library shows each element once; its variants — the same element with another look and typical values (the
  racks under the Storage Rack, the Accumulation Lane under the Conveyor…) — open with its ▾.
- **Drag** an element from the SimuLean window onto the floor. A click on its model selects the element, not a part
  of it (*Edit Element Parts* to reach the parts).
- **Place** (*Shift+P*, on by itself when an element is selected): drag the element over the floor and turn it with
  the ring around it (the cursor shows which) — 0.5 m and 15° steps, *Ctrl* to place freely; drag on empty floor to
  move the view, *Shift*-drag to select with a frame; right-click it for turn 90°, select all of its type, align in a
  row, distribute evenly, connect, duplicate, delete.
- **Connect** (*Shift+C*): drag from one element to the next, or click one and then the other; *Connect in order*
  chains a selection along the line's main axis (X or Z). One line at the top of the view says what the tool is doing.
  **To leave it**, press *Connect* again or *Esc* (once more if a connection was half made): while it is on, a click connects instead of selecting.
- **Disconnect**: with *Connect* on, click a line and press *Delete*, or right-click it to delete or reverse it. *Ctrl+Z* brings it back.
- **Set it up**: with an element selected, the Inspector has its usual settings in *Parameters* (the process time, the servers…), and *Flow*, *Resources* and *Reactions* folded under them.
- **The look of a station** is all in *Visual* in its inspector. *3D model* shows the model that is seen: drop a prefab or a model file there, empty it to go back; *Look* offers the ones it comes with and *Turn* turns it.
  *More of the look* hides parts of the model, or shows a mark on the floor or nothing instead. A Source, a Queue and a Sink take a model too, at its own size
  (step by step: [`Change-How-It-Looks.md`](../wiki/Change-How-It-Looks.md)). The look does not change the results, except the walk of a *Straight* or *Grid* team, which goes to the place the model gives.
- **Several elements of one type** can be edited together in the inspector: a value set there applies to all of them. *Copy settings
  from…* gives them the settings of one, and *Table…* (or *SimuLean ▸ Element Table*) shows them with a row each. In any inspector, *More* holds the seldom used settings and names
  those you changed, and a time that varies shows the shape of its distribution with the mean marked.
- **Without a mouse** (a laptop pad): drag on empty floor to move the view (Place), or Unity's own *Ctrl* + *Alt* +
  drag or the hand tool (*Q*); right-drag orbits, two fingers zoom.
- **Several layouts of one model**: in the SimuLean window, *Build ▸ Model*, *Layouts ▸ + New* makes one; move, change, add or
  delete what you like in the scene and press *Save*. The scene as saved is the *Base*, which every layout starts from: it is
  not changed, and it cannot be saved while a layout is open. *Layout* in the bar of the Scene view goes from one to another and back to the base;
  *Differences* says what a layout changes. To compare them, tick them and press *▶*: each runs on the same seeds, and the table
  shows the difference from the base. In an Experimenter each scenario can run its own layout.

## Sending a model

- **To send it**: *Models ▸ My models*, *Export…* in its row, or *SimuLean ▸ Export Model…* for the one that is open. It is one file, `<Model>.simulean`, for an e-mail or a hand-in. It is a copy: your model stays, and what you change afterwards is not in the file.
- **To open one**: *Open file…* beside *New model*, or *SimuLean ▸ Open Model File…*. It comes into *My models* as a copy of your own, and changes neither the file nor the sender's model. To send it back, export it.
  It takes the name of the file, so hand-ins saved as `Garcia_Lab2.simulean` are told apart. It is never written over a model of yours: with the name taken, it is `Name_2`. A double click on the file does not open it.
- **It takes** the model as it was last saved: the scene, its card and picture, its layouts and experiments, the files of its tables, its choice rules, and what it uses from other folders of the project, with what those use in turn, and the tables that an experiment or a layout puts in the place of others.
- **It does not take** your saved results, tables of the project's database, data files outside the project, or the content of the packs. *Export…* says what stays, and *Open file…* which packs are missing, and installs them.
- **A model can bring code** (choice rules in C#). SimuLean asks before it comes in: open it only if you trust who sent it. Code that does not compile in your project is refused.
- **It cannot start a program without asking.** A model without code can still name a planner registered on your computer, a method that a button calls, a file on another computer or a database outside your project: SimuLean lists them and asks. The *Ffmpeg Path* of its recorder is taken out, and you are told; a file that holds a program is refused.

## Checking and understanding

- **Model Check** (*SimuLean ▸ Model Check*): what is wrong in the open model, one line each. A click goes to the element, and a button
  fixes it where a fix exists. *Check* reads the model again after a change.
- **Model Map** (*SimuLean ▸ Model Map*): the model drawn as boxes and lines, by its flow or as placed in the scene. Drag to move, wheel to zoom, *Fit* to see everything. Nothing is changed from it.
  - *Decisions*: choose a box to read them; click one to mark what it names. With nothing chosen, *Read all of one kind* lists every routing, every wait… In Play each has its counters beside it.
  - *Search*: a name, a type or a label. `item.colour` lists each place that sets it and each that reads it, and a click goes there; *Enter* goes to the next match. The filters look only at what sets it
    or reads it, at one kind or type of object, or at one kind of decision.
  - *Labels*: with nothing chosen the panel lists every label of the model; with an object chosen, also what acts on it. *Only neighbours* leaves that object and what is connected to it, which helps in a large model.
  - *Follow an item* goes through the model step by step, with what is decided at each place; you choose the way where it parts. *Busy* shows the share of time each one works in the last results.
  - *Export*: a page to explore in any browser without SimuLean (HTML), a diagram that a drawing program can edit (SVG), a picture (PNG), or its logic as text, to read it whole or to hand it to an assistant.
    *Light* draws the map on white.

## Running and comparing

- Next to **Play**: *Game / Scene* switches between the two views, *Maximize* plays with the Game view full size. In
  Play, the Hierarchy shows each element's state with a mark: ▶ working, → on its way, S set-up, … waiting,
  II blocked, × stopped or broken, – idle or off shift, in the colours of the charts.
- **Only the results**: *Run Headless* on the Simulation Clock runs the whole time in the background, much faster than Play, with the same numbers for the same seed. *Show in Results* opens them.
- **Experimenter** (*Experiments* tab ▸ *Create Experimenter*): the parameters that change, a scenario for each combination you want, what is measured, and *Run All*. Every scenario has the same random
  numbers, so a difference comes from the scenario and not from luck.
- **Optimizer** (*Create Optimizer*): the ranges of the parameters and the fitness, minimised or maximised; an algorithm looks for the best. *Compare with…* tells which algorithm suits the problem.
- Both, step by step: [`Headless_And_Experiments.md`](../../Assets/Docs/Headless_And_Experiments.md). Reading the results and making charts: [results-and-data.md](results-and-data.md#reading-them-in-the-results-tab).

## Coming from another tool

| You may expect | In SimuLean |
|---|---|
| A station with its own input queue | A Multi-Server has **no queue**: put a Queue in front |
| A blocked source to keep generating (or to count lost arrivals) | An InterArrival Source **waits** with one item; add an unlimited Queue to keep orders, or route to a "Lost" sink to count them ([recipe](recipes.md#arrivals-and-demand)) |
| A queue sorted by priority | Queues are oldest first; sort with a list and an order query, or let the receiver choose (`AnyAccepted`) |
| A conveyor with travel time | The Conveyor (a Length-Limited Lane with `speed`, 0.3 m/s) takes its length ÷ `speed`; `speed = 0` = an accumulation lane with no transit time |
| Setup times on a machine | `setup` on the Multi-Server / Combiner, with a matrix per pair of products ([`Setups_And_Changeovers.md`](../../Assets/Docs/Setups_And_Changeovers.md)) |
| A Combiner input per component | K requirements → **K + 1** inputs (input 0 is the main item) |
| Utilisation over the time on shift | `utilization` is over all the time; `utilization_onshift` over the time on shift |
| A seed per run | A stream per element, keyed by its name: renaming an element changes its draws |
