# Planners in Python

A team in batches (*Assignment = Batch*) can hand its decision to a planner: at each tick of the *Batch Period*
(0 = at every change) with a free member and waiting work it is given the state of the team and answers who does what, in which order. This folder holds
what a planner written in Python needs; any solver can be behind it, and SimuLean does not know there is one.

| File | |
|---|---|
| `simulean_planner.py` | the package, one file, nothing but Python 3.8 or later |
| `my_planner.py` | the one to start from; the SimuLean window copies it where you say |
| `examples/nearest_first.py` | the shortest heuristic |
| `examples/optimal_assignment.py` | what the batch does by itself, written in Python: the same run. Beat this one |
| `examples/milp_order.py` | a MILP that assigns **and orders**, counting on the vehicles about to be free; HiGHS through SciPy (`pip install scipy`) |
| `examples/milp_ahead.py` | the same MILP, told also of the work that is not ready yet |
| `examples/milp_rounds.py` | a MILP that makes **rounds**: which loads go together, on whom, and the order of the stops. Exact and slow: up to 6 loads, to measure another method by it |
| `examples/quiet_ways.py` | the batch's own assignment, and for each vehicle the way that arrives first counting on the others (a team under traffic control). A sketch to start from |
| `examples/carts.json`, `examples/vans.json` | questions by hand, to try them; the second one with rounds |

```
python examples/milp_order.py --replay examples/carts.json
```

## One of your own

```python
from simulean_planner import serve

def my_planner(state):
    return {m.id: [t.id] for m, t in zip([m for m in state.members if m.free], state.tasks)}

if __name__ == "__main__":
    serve(my_planner, parameters={"weight": 1.0})
```

- `state.members`, `state.tasks`: who there is and what waits (`Member`, `Task`). `state.empty_time(member, task)`,
  `state.duration(member, task)`, `state.matrix(member)`: the times. All of them are **expected** times without other
  traffic, in the model's units; **unknown is `None`**, never 0 (`unknown=` gives another value); no way there is `None` too. A place
  that is `None` is nowhere in particular (a team that does not travel) and takes no time: a member whose `free_at` is `None` has no known place either.
  From another place: `state.empty_time(member, place_or_task, start=place_or_task)`. With something on board: `state.loaded_time(member, place, start)`;
  `state.loaded_time(member, task)` is the task's own move, which may have a time of its own. `state.places(member)` and
  `state.matrix(member, "empty")` (`"loaded"`, `"distance"`): lists, the row is where it starts.
- Of a member also `state` (`free`, `busy`, `stopped`; `free` for short), `in_hand` (the ids of what it has begun), `idle_place` (where it goes while it is given nothing);
  of a task `kind`, `source` and `target` (elements), `asked_at`, `priority` (higher first), `eligible`. `state.params` holds the parameters, `state.closed` what is over.
- The answer: a dictionary, tasks in order per member; `Plan(...)` to add its value and bound; `NO_PLAN` to leave this tick
  to the batch. A task not named is left for later (`Plan(…, left_out=[…])` says it, for the reports); `Plan(…, ask_again_at=time)` asks for another question then, for work that is too early. Only the first task of each free member is given; the plan is asked
  again at the next tick, with the last one in `state.last`.
- **Looking ahead**: with `serve(…, reads=["announced"])`, `state.announced` holds the work that is not ready yet, with
  `ready_at`, when it is expected to be (`asked_at` is `None`; `drop` too while it is not chosen). It keeps its id when it
  passes to `state.tasks`, or is in `state.closed` as `withdrawn`. A free member whose first task is announced goes to its
  pick-up and waits there; `Wait(task, until)` in place of the task says until when.
- `reads` may also ask for `"absences"` (`member.absent_from`, `absent_until`: its next planned stop; `finishes_first`: it ends its task before it stops, otherwise the task stands meanwhile), `"charge"`
  (`member.charge`, `charge_below`, `charge_time`) and `"blocked"` (`state.blocked`: loads that are ready and have no room
  where they go; to know, not to give).
- **The traffic**: with `reads=["traffic"]`, in a team under traffic control, `state.traffic` is the network and who is on it
  now. `nodes`, `zones` and `vehicles` go by id; `tracks[a][b]` is the track from `a` to `b`, with its `length`, its `capacity`
  and the vehicles that `held` it, and how long vehicles `wait` lately before entering it (the mean of the last 10 that asked
  for it, and of those waiting now for longer), as last known at `wait_at`: give old news less weight, or a track that was
  jammed once is never taken again. It is the form `networkx.DiGraph(state.traffic.tracks)` takes. A vehicle has `at`, `next`,
  `next_at` and the `way` still ahead of it; one that is none of `state.members` is another team's. It is the situation at `state.now`, also in a team with a *Plan Latency*. A large network makes
  large messages (over 100 KB in a terminal), so ask for it only if you use it.
- **The ways**: a planner that reads the traffic may say by which nodes a member goes, with `Go(task, empty, loaded)` in place of
  the task: `empty` from `member.free_place` to `task.pickup`, `loaded` from there to `task.drop`, both ends included (`None`: the
  shortest; `until=` as in `Wait`). They follow the tracks, pass no node twice, and are for the first task of a member; those of the later ones are asked
  for again when their turn comes.
  `Plan(tasks, ways={member: [nodes]})` changes the way of a member that is on the move, to the same place: from the next node it
  gets to (`vehicle.next`, or `vehicle.at` when it waits) to the last of `vehicle.way`. It takes it when it can go on by it at once.
  A member already on its way to work that is announced is changed like this too: a new `empty` for that work says nothing to it.
- **Rounds**: with `reads=["rounds"]`, in a team with a *Capacity*, a member may carry several loads in a trip. `member.capacity` is
  how much it carries, `task.size` how much of it the task takes (`None`: it always goes alone). In place of a task, answer
  `Round([("pickup", "T1"), ("pickup", "T4"), ("drop", "T4"), ("drop", "T1")])`: every load picked up and then dropped, once each, and never above
  the capacity. The pick-ups may be in several places and between drops. A round that breaks this stops the run and says why. It is
  done as it was told: once it begins, the planner is asked again only for what comes after. Announced work cannot be in one, nor can
  its ways be chosen. `state.loaded_time(member, to, start)` and `state.handling(member, task)` (the times to load and to unload) help to time the stops.
- `task.not_before` is when its destination takes it from (`None`: always): a member that comes earlier waits there. It is told to every planner.
- In a team with a *Plan Latency* the plan takes effect at `state.applies_at`. The members are told as they will be then:
  what they will have started counts as in their hands, and `free_at` comes after it.
- `task.due` is when the task should have ended (`None`: it has no due time).
- **What it remembers goes in `state.memory`**, empty at the start of each run. One process serves many runs: anything
  kept elsewhere makes the results depend on the order of the runs.
- **Reproducible:** random numbers from `state.random`; a solver limited by nodes or iterations, never by seconds, and with
  one thread or a deterministic mode. The order of a Python `set` is fixed when SimuLean starts the script, not in a
  terminal: sort what comes out of one.
- Once `serve` is called, `print` and what a solver writes go to the error stream; the end of it is in the error when a run stops. What a script prints
  before it (at its top, or a program it starts there) does break the exchange.
- `--save FOLDER`, as an argument of the registered program, keeps every question in a file, with the parameters and the seed of its run; `--replay FILE…` plans them
  again from a terminal or a debugger, without SimuLean, each as the first of its run: `state.memory` is empty and `state.random` at its beginning. It tells what SimuLean would refuse of the plan (an unknown task, a round over the
  capacity…; not the ways) and ends with code 1; `check_plan(state, plan)` is the same from your own code.

## Registering it

In Unity: window *SimuLean ▸ Settings ▸ Planners*, which also tries it (guide: `Assets/Docs/Planners.md`).

A model names a planner; which program that is, each machine knows: a file in the user's profile, written only by a
person, with the full path of `python.exe` and of the script: `%APPDATA%\SimuLean\planners.json` (Linux:
`~/.config/SimuLean/planners.json`). The window writes it; on a computer without Unity, for the runner, write it by hand:

```json
{"format": 1, "planners": [
  {"name": "my_milp", "executable": "C:\\Python313\\python.exe", "arguments": ["C:\\planners\\my_milp.py"],
   "maxProcesses": 4, "startSeconds": 30, "answerSeconds": 60}
]}
```

Then, in the *Resource Team*: *Assignment* = Batch, a *Batch Period*, *Planner* = `my_milp` and a *Longest Wait*. **A registered program runs with your
permissions**: read other people's planners before registering them. A study keeps several of its processes at once: with
a solver licence for one, give the program a `maxProcesses` of 1 (the editor and the runner outside it count apart).

## Any other language

The program reads one JSON object per line from its standard input and answers each with one line on its standard output
(UTF-8, nothing else there), until its input closes. Contract version 0: it may still change.
An answer is one object, whole, in one line. A field that is not in this table, one said twice, a number written as a text or a list that is
not a list is an error that names it: a mistake in a name is never taken for "nothing said".

| It is told | It answers |
|---|---|
| `{"type": "hello", "version"}` | `{"type": "hello", "version", "name", "plannerVersion", "reads": ["announced", "absences", "charge", "blocked", "traffic", "rounds"], "parameters": [{"name", "value"}]}` |
| `{"type": "startRun", "run", "team", "seed", "secondsPerUnit", "parameters"}` | `{"type": "ready", "run"}` |
| `{"type": "plan", "run", "seq", "now", "period", "last", "closed", "members", "tasks", "times"}` (`examples/carts.json`) | `{"type": "answer", "run", "seq", "status", "objective", "bound", "plan": {member: [task]}, "leftOut", "askAgainAt"}` (the last two may be missing) |
| the same, with what its `reads` asked for: `"due"` and `"notBefore"` in the tasks that have one; `"capacity"` and `"idlePlace"` (where one that is given nothing goes by itself, when it parks; of one at work, from the place where it will be free) in the members and `"size"` in the tasks (rounds); `"announced"`, tasks with `readyAt`; `"blocked"`, tasks; `absentFrom`, `absentUntil`, `finishesFirst` (only where true), `charge`, `chargeBelow`, `chargeTime` in the members; `"traffic"`: `{"nodes": [{"id", "x", "y", "z", "capacity", "closed", "held"}], "tracks": [{"from", "to", "length", "maxSpeed", "capacity", "held", "wait", "waitAt"}], "zones": [{"id", "nodes", "capacity", "held"}], "vehicles": [{"id", "state", "at", "next", "nextAt", "way", "loaded", "speed", "speedLoaded", "reach"}]}`, one track per direction, without `capacity` where any number fits, `held` where there is nobody, `closed` where it is open, `wait` where nobody has asked for it. `"appliesAt"` when it is not now | in a list, `{"task", "waitUntil", "emptyWay": [node], "loadedWay": [node]}` in place of a task, each but the first only when it is said; or a round, `{"stops": [{"pickup": task}, …, {"drop": task}]}`; `"ways": {member: [node]}` beside `"plan"` for those on the move |
| `{"type": "endRun", "run"}` | `{"type": "ended", "run"}` |

| Field | |
|---|---|
| `members[]` | `id`, `class`, `state` (`free`, `busy`, `stopped`), `freeAt` and `freePlace` (null: unknown, or nowhere in particular), `inHand` (task ids) |
| `tasks[]` | `id`, `kind`, `from` and `to` (elements), `pickup` and `drop` (places; work that is no transport has `work`, and its `drop` is where it is done), `askedAt`, `priority`, `eligible` (member ids); only where they differ from the class's: `load`, `unload`, `travel` (its own move), `work` (no transport: how long) |
| `times` | by class: `places`; `empty`, `loaded` and `distance`, matrices with a row for each place it starts from; `load`, `unload`. null: unknown, or no way |
| `last` | the last plan, as it was answered: `{"plan": {member: [task]}}` (null: none) |
| `closed[]` | what is over since the last question: `id`, `how` (`done`, `cancelled`, `withdrawn`), `outsidePlan` |
| `status` (answer) | `Optimal`, `Feasible` or `NoPlan` (the team's own batch assigns this time) |

An empty list or object may be missing; so may any field that is null. Times are numbers in the model's unit, `secondsPerUnit` seconds each. The program has as long to answer as its
registration says (`startSeconds`, `answerSeconds`). What it writes to its error stream is read all the time and its end is shown when it fails. Pass over fields you do not know: a later
version may add some; a type of message you do not know is answered with an `error`.

`{"type": "error", "message"}` answers anything it cannot do, and stops the run. The teams of one run share the process, told
apart by `run`, which is only a label: it depends on what ran before.
