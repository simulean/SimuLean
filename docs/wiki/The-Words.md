In Spanish: [Las palabras](https://github.com/simulean/SimuLean/wiki/Las-palabras)

The words you need to follow a tutorial. Other simulators use other names for the same ideas: the last column has the usual ones.

## The model

| In SimuLean | What it is | Elsewhere |
|---|---|---|
| **Item** | What goes through the model: a part, a patient, an order, a pallet. | entity, token, transaction |
| **Element** | A piece of the model that items go through: a queue, a machine, a storage. | block, node, fixed resource |
| **Connection** | The way from one element to the next. Its direction is the way the items go. | link, connector, arc |
| **Source** | Where items come into the model, at random times or from a table. | arrival, generator, create |
| **Queue** | Where items wait. It holds a number of them. | buffer |
| **Multi-Server** | A machine or a counter that works on one or several items at once. It has no waiting room of its own. | server, processor, activity |
| **Combiner** | Joins a main item with others: an assembly, a kit. | assembler, join, match |
| **Sink** | Where items leave the model. | exit, dispose |
| **Label** | A piece of data on an item: its type, its priority, its due date. | attribute |
| **Expression** | A short formula, such as `item.type == 'A'`, that decides or calculates something. | formula |

## Who works, and who decides

| In SimuLean | What it is | Elsewhere |
|---|---|---|
| **Team** | A group of people, vehicles or cranes that the elements share. | resource pool, operators, transporters |
| **Member** | One of the team: one operator, one forklift. | resource unit |
| **Transport network** | The tracks and crossings that vehicles follow. | path network, guide path |
| **List** | A board where work is offered, and where machines or people take what suits them. | shared queue, dispatch list |
| **Signal** and **reaction** | An element signals that something happened, and a reaction does something about it: "when the buffer is full, stop the supply". | event, trigger |
| **Downtime** | What stops an element or a team: a failure, a shift, a planned stop. | failure, schedule, breakdown |
| **Planner** | A program of yours that decides who in a team does what. | dispatcher, external scheduler |

## Running and comparing

| In SimuLean | What it is | Elsewhere |
|---|---|---|
| **Headless run** | A run without the 3D view: only the results, much faster. | batch run, fast mode |
| **Seed** | The number that the random times start from. The same seed gives the same run. | random stream |
| **Replication** | The same model run again with other random numbers. One run is one possible day; you need several. | run, repetition |
| **Warm-up** | The beginning of a run, left out of the results because the model starts empty. | transient period |
| **Parameter**, **scenario**, **metric** | What you change, one set of values for it, and what you measure. | factor, configuration, response |
| **Experimenter** and **Optimizer** | One compares the scenarios you give it. The other looks for the best values by itself. | experiment manager, optimisation tool |
| **Model card** | The page of notes of a model: what it represents, its figures, what it takes for granted. | model documentation |

Every element, in detail: [element reference](https://github.com/simulean/SimuLean/blob/main/docs/guide/elements.md). If you come from another tool, the guide has a table of
[what works differently](https://github.com/simulean/SimuLean/blob/main/docs/guide/README.md#coming-from-another-tool).
