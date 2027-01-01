# SimuLean from Python

A program of yours gives values to a SimuLean model and reads what comes out: to optimise it with any library, to explore it, or
to use it inside a larger calculation. The simulation runs in SimuLean's runner, which keeps the model loaded and runs in
parallel; neither Unity nor any Python package is needed. Python 3.8 or later.

```python
import simulean

with simulean.load("plant.json") as model:
    r = model.run({"Cutting.capacity": 2}, metrics={"made": "Shipped.input"}, replications=10)
    print(r["made"].mean, r["made"].half_width)
```

## Start

1. In the editor, *Export for Python…* in the *Experiments* tab of the SimuLean window. It writes the model (`plant.json`), the module (`simulean.py`)
   and a script that already runs (`plant_study.py`).
2. `python plant_study.py`.
3. The script saves `plant_results.json`: open it in the *Results* tab of the SimuLean window (*Open…*).

Export again when the model changes: the script is kept as you left it. A program that had the old file loaded is told so, and does not
mix the two.

**The runner** is the program that simulates. The editor keeps one in its project, and the module finds it there. On a computer
without the project, download `SimuLeanRunner-<version>-<system>.zip` from the
[releases](https://github.com/simulean/SimuLean/releases) (Windows x64, macOS on Apple silicon, Linux x64), and say where it is
with `simulean.load(..., runner=...)` or the environment variable `SIMULEAN_RUNNER`.

## What can be set and read

```python
for p in model.parameters("cutting"):   # those with this text in their path
    print(p["path"], p["kind"], p["value"])
for m in model.metrics("shipped"):
    print(m["path"], m["value"])         # its value in one run of the model as it is
```

A value is a number, a text (an option, an expression), a bool or a list of numbers; numpy's are taken too. `min` and `max`
in `parameters()` are a suggestion for a search, not a limit. A parameter of kind `integer` refuses 2.7 instead of rounding it: with
an optimiser of real numbers, round before you ask, or tell it which are whole.

`parameters()` lists the numbers of the distribution that each element has. To give it another, say its type and its numbers in the same
point: `{"Cutting.delayStrategy.strategyType": "Constant", "Cutting.delayStrategy.constantValue": 8}`.

A name the model does not have raises `RequestRefused`, with the closest one, and nothing is run.

## Many at once

```python
points = [{"Cutting.capacity": n} for n in range(1, 9)]
results = model.run_many(points, metrics={"made": "Shipped.input", "lead": "Shipped.tis_avg"}, replications=10)
for r in results:                        # in the order of the points
    print(r.values, r.status, r["made"], r["lead"].values)
```

Give the runner as many points as you can in one call: they run in parallel, and one by one they do not. `results.to_records()`
is ready for `pandas.DataFrame`.

`run_many` never loses the good points for a bad one. Look at `status`:

| | |
|---|---|
| `ok` | every replication ended |
| `stalled`, `deadlocked` | it ran and has values, but work was left waiting for good |
| `failed` | it could not be run; `error` says why, and its means are nan |
| `timeout` | `timeout=` seconds passed before all its replications ended |

`run`, for one point, raises `RunFailed` for the last two.

The **mean** is of all the replications. If one has no value (nothing left the system, say) the mean is nan, not that of
the others, which would flatter the point; `values` has them one by one, in the order of `r.seeds`.

## Seeds

The replications of every point use the same seeds (`seed`, `seed + 1`…), as in the Experimenter: two points differ by their
values and not by their luck, so fewer replications tell them apart. The same call gives the same numbers. A long search
over the same few seeds may end up choosing what suits them: run the finalists again with others (`seed=1000`) and more
replications, as the SciPy example does.

## Optimising

| | |
|---|---|
| [`examples/scipy_search.py`](examples/scipy_search.py) | one objective, a cost made of several metrics, whole numbers: SciPy's differential evolution |
| [`examples/optuna_search.py`](examples/optuna_search.py) | two objectives and their front, in batches: Optuna |

Both use `examples/flow_line.json`. Ask for candidates in batches and give each batch to `run_many`; Optuna's `n_jobs` would only
make threads wait for each other, as a model runs one request at a time.

## Results in the editor

`model.save("study.json", results)` writes them with every statistic of every element, for the *Results* tab. The points are run again to
record them (same seeds, same numbers), so after a long search save the few that matter. `names=` gives them names for the charts.

## Good to know

- **Another version.** The model file says which SimuLean wrote it. If the runner is of another, `load` warns, since the
  results may differ from the editor's; with `strict=True` it refuses. It also warns of old names of settings that it still
  understands, and an error in a file of another version says which one wrote it.
- **Several processes.** A model can be sent to other processes (`multiprocessing`, `joblib`): each starts one runner and keeps it. Load it with
  `threads=1`, so that they do not compete for the processors.
- **Time.** A run cannot be stopped half-way: out of `timeout`, or with Ctrl+C, the module ends the runner and starts another at the
  next call, which takes a moment.
- **What the model takes from outside.** Its data tables go inside the file. A Source with a *Table Source* (`sql:…`, `naval:…`)
  reads its database or file at each run, so it has to be there, at the same path; a model with a planner in another program needs that planner registered on the computer.
  A model that needs Unity's physics is refused when it is exported, with what to do.
- **Not for deciding inside a run.** A program that gives a team its tasks while the model runs is a planner: [`Tools/Planner`](../Planner/README.md).

`python test_simulean.py [runner]` checks the module.
