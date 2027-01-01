# When a model does not do what you expect

First, *SimuLean ▸ Model Check*: it lists what is wrong in the open model, and a click takes you to it. If it says nothing, look for what you see here. In Play, click an element to see what it holds and what it waits for.

## It does not move

| What you see | Usual reason | What to do |
|---|---|---|
| Nothing comes out of the Source | It has no *Next Elements*, or the next one is full | Connect it. A Source that waits for room creates no more items: put a Queue after it |
| A station is **BLOCKED** | What comes after it is full, stopped, or does not admit that item | Look at the next element: its capacity, its state, its admission. The cause is there, not in the station |
| A station is **WAITING_FOR_RESOURCE** | Nobody of its team is free, or nobody has what it asks for | See the members in Play. Is the team off shift? Does a requirement ask for a skill that no member has? |
| A Combiner waits with an item inside | A component is missing | See how many of each it asks for, and which input is which (*Next Elements* of those that feed it) |
| An item stays in a queue and others wait behind | The first one is refused, and the queue only offers the first | *Release order* = *Any Accepted* |
| It stops for good, with items inside | A circle: each one waits for the next | Give room to a loop (a Queue where items come back), or take the resources of several teams all at once. *Stop When Empty* on the clock ends the run and says so |
| A gate that depends on the hour never opens | A condition with `now()` is not looked at again by itself | A reaction with the *Retry* action, on a clock signal |

## The figures are strange

| What you see | Usual reason | What to do |
|---|---|---|
| Times 60 times too large or small | The times are in another unit | *Seconds per Time Unit* on the Simulation Clock: 1, 60 or 3600. A team in *Physical* units goes in m/s whatever the unit |
| The queue before the machine is short, but work is late | The part is already in the machine, waiting for its operator | Read `state:WAITING_FOR_RESOURCE` of the machine |
| Fewer arrivals than expected | The Source waited with an item in hand | An unlimited Queue after it |
| Everything goes to one of the machines | *First Available* looks at them in order | *Shortest Queue* or *Round Robin* |
| Items go to a Sink that was only for the surplus | A Sink always accepts, and it is connected first | Connect it last |
| A Sink's utilisation is 100 %, or its stay is 0 | They mean nothing in a Sink | Its time in the system: `tis_avg` |
| Each run gives other results | The seed is random | *Seed Mode* = *Fixed* on the clock; and to decide, several replications |
| Two scenarios differ a little | It may be chance | [A fair comparison](recipes.md#running-and-measuring) |
| The first hours are better than the rest | The model starts empty | A warm-up |
| The results changed after renaming an element | Its random numbers go by its name | It is another sample, not another model: use replications |

## It is still not clear

- Make it small: a copy with two or three elements where it still happens. Most times the cause appears on the way.
- Ask an assistant connected to Unity: its `simulean_diagnose` tells what each element holds and waits for.
- Or ask us, with the model: *Export…*, in the *Models* tab of the SimuLean window, makes one file with what it needs.

How each element behaves when it cannot go on: [elements.md](elements.md). How items move: [mechanics.md](mechanics.md).
