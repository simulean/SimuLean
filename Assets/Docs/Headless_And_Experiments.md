# Headless runs, experiments and optimisation

How a SimuLean model runs without the scene, and how the Experimenter and the Optimizer use that. Architecture
details: `docs/architecture.md` §3.5 (pipeline), §3.19 (optimisation core, parameters), §4.4 (Experimenter), §5
(Optimizer).

## One model, two ways to run it

A scene is **extracted** into a `SimulationConfig` (`SceneExtractor.Extract(root)`), which the engine **builds**
(`HeadlessModelFactory.BuildModel`) and **runs** (`StartModel`, `clock.AdvanceClock(time)`). A Play-mode run does
exactly the same — with the scene's components as the views of the engine elements (`SceneModelBuilder`) — so a
headless run gives the same results as the scene for the same seed.

```csharp
SimulationConfig config = SceneExtractor.Extract(root).Config;   // main thread (reads Unity components)
var clock = new SimClock(seed);
var model = new HeadlessModelFactory(clock);
model.BuildModel(config);
model.StartModel();
clock.AdvanceClock(1000);                                         // any thread: no Unity
```

- **Seeds.** `new SimClock(seed)` makes a run reproducible; each element draws its own stream (keyed by its name), so
  adding an element does not change the others' numbers. The scene uses the clock's *Fixed* / *Random each run* mode.
- **No files at run time.** Schedule tables, timetables and calendars are copied into the config.
- **A model written in code** (no scene) builds the same way: see `Assets/SimuLean.Net/Testing/ReferenceModels.cs`.
- **Quick run from the editor:** *Run Headless* on the Simulation Clock. *Export* writes it in the format you choose, *Show in Results* opens
  the charts (SimuLean window ▸ Results: metrics per scenario with confidence intervals, a statistic per object, the
  time per state, the series over time — set *Series Interval* on the clock to record them).

## Experimenter

Scenarios × replications of the scene (*SimuLean ▸ Experiments*, or *Experiments* in the SimuLean window).

1. **Parameters** — pick an element, a resource team or a downtime, then *what*: the list shows every parameter it
   has (numbers, options, yes / no, vectors, the numbers of its distributions, user properties…), with its kind and
   current value. A source's schedule can also be a parameter (order of the rows, a 0 / 1 column).
2. **Scenarios** — one row each: a value per parameter (a number, an option from the list, a tick, or values
   separated by commas), and the replications.
3. **Metrics** — a name and a statistic of an element, a team or a list (`input`, `stay_avg`, `utilization`,
   `state:NAME`, `member:NAME`, and `tally:NAME:mean` and the like for the item statistics of the element…). One that is no longer offered stays, and is marked *(not offered now)*. The name is yours (*Pick 1*, *Mean wait*); two that differ only in signs or spaces are refused.
4. **Run** — *Headless* (background, in parallel, Edit or Play mode; replication r uses the seed base + r − 1 in every
   scenario, so scenarios compare on the same random numbers) or *in the scene* (Play mode, each scenario once,
   visibly). The results are exported to the results folder (SimuLean window ▸ Settings ▸ Results; default `SimuLeanResults/`)
   in the chosen *Export Formats* (none by default: the *Results* tab shows them
   and exports them when you ask; Excel, CSV, JSON, or SQLite into the project database): every run, the summary per scenario with confidence intervals, every
   statistic of elements, resources, teams and lists, and time series when *Series Interval* is set.

**The Experiments window.** *Set Up and Run…* in the inspector (or *SimuLean ▸ Experiments*) opens everything in one place, in order: *Parameters*,
*Scenarios*, *Metrics*, *Runs* and *Results*, with *Validate*, *Run* and the progress below; the progress is also in every tab of the SimuLean window, with
a way to the results at the end. *Scenarios* is a grid with a row per scenario and a column per parameter (the name and replications stay at the left, values
that differ from the first scenario are tinted), rows added / duplicated / reordered, columns filtered by a search.
With a scenario selected in the table, *Run Only* beside *Run All* runs it alone, for a quick look before running them all; its results are shown instead of the last ones.
*Copy* and *Paste* exchange the table with Excel, and *Open…* reads a CSV file made in another program — the header row names the columns (*Scenario*,
*Replications*, *Layout*, then the parameters, in any order); a paste is checked first and applied whole or not at all. The
*Results* tab shows each metric's mean ± 95 % confidence half-width per scenario after a run.
At the top of the window, *Experimenter* and *Optimizer* choose between comparing scenarios and searching for the best values. They have the same tabs, with *Objective*
(the fitness and the algorithm) where the scenarios are. Each keeps its own parameters and metrics; *Take those of…* fills the empty lists of one with a copy of the other's.

**Layouts.** When the scene has several layouts (SimuLean window ▸ *Model* ▸ *Layouts*), each scenario chooses the one it runs, and
*+ Layouts* adds a scenario for each. The scenario's values are applied to its layout: a value of something the layout does not
have is left out, and *Validate* says so, as it does when a value takes back what the layout changes. They run headless, started outside
Play; the scene has to be saved and goes back to its base. To compare the layouts as they are, without scenarios, tick them in the
*Layouts* section and press *▶*: the table gives each mean and its difference from the base, run by run on the same seeds.

## Optimizer

The same parameters (with a range for numbers) and metrics, plus:

- **Goal** and **Fitness** — whether to minimise (as a new search does) or to maximise, and the expression, over the metric names and the numeric parameters' names, e.g.
  `throughput - 60 * servers`. A name with spaces or signs is written with _: *Pick 1* is `Pick_1`. The best is shown with the fitness as you wrote it, also when it is minimised.
- **Algorithm** — *Genetic Algorithm* (several parameters of any kind), *Simulated Annealing* (improves one solution by small steps:
  fewer runs than a population), *Tabu Search* (whole numbers, options and orders: it does not go back where it was, so it leaves a
  solution that is only good nearby), *Differential Evolution* (several real numbers, or whole numbers with a wide range), *Bayesian
  Optimisation* (it learns from each candidate which one to try next: the one for runs that take long and few parameters; it simulates a few at a time, so with quick runs the others end sooner), *Every
  Combination* (tries them all, sure of the best: a few whole numbers or options) or *Random Search* (a baseline to compare with);
  the inspector says under each one when to choose it; any `AlgorithmSettings` subclass appears in the list.
- **Compare with…** — other algorithms on the same problem, each with its settings, to know which one suits it. Every search has the same
  number of candidates (Max Evaluations, or what the shortest of them plans) and the same runs of each, and each algorithm searches several
  times (*Searches of Each*) with other seeds: one search says as much of its luck as of the algorithm. The Results tab draws how far
  each one is from the best solution of all, candidate by candidate, and gives its mean, best and worst search and the candidate at which it found its best.
- **Budget** — replications per candidate (common random numbers), run time, seed, max evaluations / seconds,
  threads. *Run Optimization* runs in the background; the best values and metrics are the result, and the
  best solution re-run for every replication is exported like an experiment (with the history per iteration).
- *Validate* says everything that is missing, or how many candidates and runs the search takes. When every candidate gives the same
  fitness the status says so: the parameters do not change the metric within their ranges.
- The Results tab shows *The search* (how the best improved, and the candidates, best first), and *Export ▸ Report of this view* writes what the tab shows
  as one HTML page. *Export* asks for the format: Excel, CSV, JSON, the project database, or the tab's tables for LaTeX.

## Let others try the model: the *Experiment* page in Play

Who only looks at the model can change what you let them and compare, without the Inspector: the *Experiment* and *Results* tabs of the runtime HUD. They are grey until the Simulation Clock has something to offer:

- **Levers** — the parameters they may change, one per line: `team:Nurses.members: label="Nurses per shift" min=4 max=12`, or a choice, `Queue.capacity: options=5|10|20`. The path is that of a study's parameter.
- **Scenarios** — named sets of values, with a title and a line that explains each; one can be the *base*, against which the others are compared (none = the model as built).
- **Experiment Replications** — how many runs a comparison starts with (0 = 10, at most 100).

In Play, *Apply* takes the values before the first run, and *Apply and restart* once it has started: they never change in the middle of a run. *Compare* runs the ticked scenarios without the 3D view and shows each mean with its interval and
its difference from the base. None of it touches the model that you built.

## Adding things

- **A new algorithm** (own or a library adapter): an `IOptimizationAlgorithm` in the engine (it gets the seeded
  random engine, cached parallel evaluation, budget and history from `OptimizationRun`) and an `AlgorithmSettings`
  subclass in `Assets/SimuLean.Optimization/Setup` — nothing to register.
- **A new element type or setting**: numbers, bools, options (enums), number arrays and distributions
  (`SamplerSettings`) are parameters automatically; declare every text or list setting by its `[Setting(Role = …)]` in
  the settings class (a choice, an expression, user properties, a file or structural). The gate fails on an undecided one.
