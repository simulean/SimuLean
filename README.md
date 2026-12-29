<h1>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/brand/simulean-logo-dark.svg">
    <img src="docs/brand/simulean-logo-light.svg" alt="SimuLean" height="64">
  </picture>
</h1>

[![CI](https://github.com/simulean/SimuLean/actions/workflows/standalone-tests.yml/badge.svg)](https://github.com/simulean/SimuLean/actions/workflows/standalone-tests.yml)
[![Release](https://img.shields.io/github/v/release/simulean/SimuLean)](https://github.com/simulean/SimuLean/releases/latest)
[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)
[![Unity 6.6](https://img.shields.io/badge/Unity-6000.6.4f1-black?logo=unity)](ProjectSettings/ProjectVersion.txt)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet)](Tools/Runner/README.md)
[![arXiv](https://img.shields.io/badge/arXiv-2611.10602-b31b1b.svg)](https://doi.org/10.48550/arXiv.2611.10602)
[![DOI](https://zenodo.org/badge/DOI/10.5281/zenodo.24460337.svg)](https://doi.org/10.5281/zenodo.24460337)

**A discrete-event simulator built to be modelled by AI agents — and by people.**

| ![Automotive plant showcase](docs/images/automotive-plant.gif) | ![AMR goods-to-person warehouse showcase](docs/images/amr-warehouse.gif) |
|---|---|
| *Showcase — an automotive plant* | *Showcase — an AMR goods-to-person warehouse* |

SimuLean is a discrete-event simulation (DES) engine in C# with a 3D modelling environment in Unity. Its models are
built, checked, run, studied and optimised either in the Unity editor or by an AI agent through **domain commands**
(`simulean_*`) of the editor's MCP server (the connection through which an agent uses the editor) — without writing code.

**Where to start**

- *You model systems and do not program*: [install](#installation) it and take the [guided tour](#in-the-unity-editor) in the Unity editor.
- *You want an AI agent to build the model*: install it, then [connect your agent](#with-an-ai-agent).
- *You program in C# or Python*: a model also runs without Unity, [from C#](#from-c-without-unity) or [from Python](#from-python).

**What it has**

- **Engine** (`Assets/SimuLean.Net`): items, buffers, stations, assembly, storage, resources with travel and traffic,
  downtime and calendars, lists, signals and reactions, statistics; no Unity dependency, so a model also runs without Unity and without graphics (*headless*).
- **Unity integration** (`Assets/SimuLean.Unity`): a library of elements and sector packs, 3D views and animation,
  connections drawn in the scene, an inspector per element, a check of the model and a map of its logic in sentences,
  a results and charts module, a video recorder.
- **Transport**: roads read from map files (OpenStreetMap, GeoJSON), vehicles that take several loads per trip, and dispatching by
  rules or by a planner of your own ([roads](Assets/Docs/Road_Networks.md), [planners](Assets/Docs/Planners.md)).
- **Studies and optimisation**: scenarios × replications with common random numbers and confidence intervals, seven
  search algorithms (genetic, annealing, tabu, Bayesian…) over any model parameter, distribution fitting, a results store. Studies and optimisations
  run outside the editor in the runner `simulean` ([Tools/Runner](Tools/Runner/README.md), .NET 10): the same results,
  about 10–25× faster on long runs.
- **From Python**: a program of yours gives values to the parameters of a model and reads its results, many at once, to optimise it with
  SciPy, Optuna or any other library ([Tools/Python](Tools/Python/README.md)).
- **Agent interface**: some 50 commands that cover the whole modelling cycle, with errors and warnings in every answer and a
  check before every run — see [AGENTS.md](AGENTS.md).

> **Paper.** The design of SimuLean as a simulator for AI agents and its evaluation are described in
> J. Pernas-Álvarez and D. Crespo-Pereira, *Agentic discrete-event simulation for manufacturing system design: an open
> 3D simulator, a benchmark and an industrial case*, arXiv:2611.10602 (2026),
> [doi:10.48550/arXiv.2611.10602](https://doi.org/10.48550/arXiv.2611.10602). To cite the software, see
> [CITATION.cff](CITATION.cff): [doi:10.5281/zenodo.24460337](https://doi.org/10.5281/zenodo.24460337) (all versions; each
> release also has its own DOI on Zenodo).

## Installation

No programming is needed:

1. Download *Source code (zip)* from the [latest release](https://github.com/simulean/SimuLean/releases/latest) and unzip it (or clone the repository).
2. Install the [Unity Hub](https://unity.com/download). It asks for a Unity account and a licence.
3. In the Hub, install the editor **6000.6.4f1** (Unity 6.6), this exact version; if it is not in the list, it is in Unity's
   [download archive](https://unity.com/releases/editor/archive).
4. In the Hub, *Add project from disk*, choose the unzipped folder and open it. The first time takes several minutes.
5. When the editor opens, its menu bar has a **SimuLean** menu: go on with the [quick start](#quick-start).

The rest is for some uses only:

| What | Needed for | How |
|---|---|---|
| **Unity CLI** (`unity`) | AI agents: it runs the editor's MCP server | It comes with recent versions of the Unity Hub, or see [Unity CLI](https://docs.unity.com/en-us/unity-cli/replace-mcp-server-unity-cli) in Unity's documentation. Check with `unity --version`. |
| An **MCP client** (an AI coding agent) | AI agents | Any client that speaks the Model Context Protocol. |
| **The runner** `simulean` | studies and optimisation outside the editor; Python | Nothing to do: the editor downloads it on first use (about 40 MB; Windows, macOS on Apple silicon, Linux). Until then studies run inside the editor, more slowly. |
| **.NET 10 SDK** | models in C# without Unity; building the runner; the test suites | From Microsoft's .NET download page. |
| **Python 3** (3.8 or later) | evaluating a model from Python; the full test script and the documentation generators | No packages are needed to run a model. |
| Blender | only to rebuild the 3D models (`Tools/Blender`) | |

*The runner without internet, or after changing the engine*: a .NET 10 SDK builds it, or unzip `SimuLeanRunner-<version>-<system>.zip` of
the release in the project's folder. To stop the download: SimuLean window ▸ *Settings* ▸ *Download the runner*.

Developed and tested on Windows.

## Quick start

### In the Unity editor

**The first time**, *SimuLean ▸ Guided Tour*: in about ten minutes you build a small line with a queue and a machine, watch it run, read its
results and answer a question with an experiment. It can be left and taken up later.

**To see a finished model**, *SimuLean ▸ Open SimuLean* (Ctrl+Shift+L), *Models* tab: open the tutorial *01_MM1* and press Unity's **Play** button.

**To build your own**:

1. *SimuLean ▸ New Model…*
2. *Build* tab of the SimuLean window: drag elements into the scene (*Elements*: arrivals and exits, queues and conveyors,
   stations, storage, resources; *Tools*: lists, downtimes, logic, data).
3. Connect them with *Connect* in the bar of the scene, and set their parameters in the Inspector.
4. Press **Play** to watch it, or compare alternatives without watching from the *Experiments* tab; the *Results* tab shows what came out.

The [modelling guide](docs/guide/README.md) goes on from here, with a table for those who come from another simulator.

### With an AI agent

1. Open the project in Unity and leave it open: the agent works through the open editor.
2. Add the editor's MCP server to your agent: `unity mcp configure <client>` (Claude, Cursor, VS Code, Windsurf), or by hand, with the
   full path of the project's folder:
   `{"mcpServers": {"unity-editor-mcp": {"command": "unity", "args": ["mcp", "--project-path", "<project folder>"]}}}`.
3. Restart the agent and ask it to call `simulean_types`: if it lists the elements (Source, Queue…), it is connected.
4. Tell it to read [AGENTS.md](AGENTS.md): set-up, rules and the documentation it needs. With Claude Code, the
   project's `simulean-modeller` skill loads it.
5. Ask for a model: *"Build a line with a source (exponential arrivals, mean 5 min), a buffer of 10 and two machines
   (triangular 3–4–6 min); run 10 replications of 8 h and report throughput and waiting time."*

The server also offers Unity's generic editor tools; the `simulean_*` commands alone cover the modelling cycle.

### From Python

1. In the SimuLean window, *Experiments* tab, press *Export for Python…*: it writes the open model, the module `simulean.py` and a script that already runs.
2. `python <model>_study.py`

What can be set and read, and examples with SciPy and Optuna: [Tools/Python](Tools/Python/README.md).

### From C#, without Unity

With the .NET 10 SDK, in a terminal in the project's folder:

```
dotnet new console -o MyStudy --framework net10.0
dotnet add MyStudy reference StandaloneTests/Engine/Engine.csproj
```

Put this in `MyStudy/Program.cs` and run `dotnet run --project MyStudy`. A model is a `SimulationConfig` (built in code, as here, exported from a
scene or read from JSON); a setting that the element does not have fails, naming the closest one:

```csharp
using SimuLean.Optimization;
using SimuLean.Serialization;

var model = new SimulationConfig { UseFixedSeed = true, Seed = 1, TimeUnitSeconds = 60, MaxSimulationTime = 480 };  // minutes, 8 h
var src = new ElementConfig("Src", "Source", "Src");
src.Set("mode", "InterArrival");
src.Set("interArrivalDistribution.strategyType", "Exponential");
src.Set("interArrivalDistribution.exponentialRate", 0.5);                     // an arrival every 2 min on average
var buf = new ElementConfig("Buf", "Queue", "Buf");
buf.Set("capacity", 10);
var srv = new ElementConfig("Srv", "MultiServer", "Srv");
srv.Set("capacity", 2);
srv.Set("delayStrategy.strategyType", "Exponential");
srv.Set("delayStrategy.exponentialRate", 0.28);                    // about 3.6 min each, 2 servers
var exit = new ElementConfig("Exit", "Sink", "Exit");
model.Elements.AddRange(new[] { src, buf, srv, exit });
model.Connections.Add(new ConnectionConfig("Src", "Buf", "General"));
model.Connections.Add(new ConnectionConfig("Buf", "Srv", "General"));
model.Connections.Add(new ConnectionConfig("Srv", "Exit", "General"));

var results = new Study(model)
    .Factor("Buf.capacity", 2, 5, 20)                          // three scenarios
    .Metric("out", "Exit.input")
    .Metric("wait", "Buf.stay_avg")
    .WithReplications(10)
    .Run();                                                    // a ResultSet: scenarios × replications

foreach (var row in results.MetricSummaryTable().Rows)
    Console.WriteLine($"{row[0]}  {row[1]}  {row[3]:0.0}");   // scenario, metric, mean
```

A bigger buffer delivers more (about 204, 217 and 230 items in 8 h) at the price of a longer wait (about 1.8, 3.9 and 8.6 min).

## Example scenes

Open them from the SimuLean window (*Models* tab), where each has its card: what it represents, its KPIs with their
expected values, its parameters and assumptions.

The **tutorials** are included. The others come with the **content packs**, the models, prefabs and example scenes of a sector (*Automotive*, *Healthcare*,
*Shipbuilding*, *Ports*, *Airport*, *Roads*), of the *Continuous* module and the *Showcases*, which are downloaded apart: SimuLean window ▸ *Build ▸ Library ▸ Pack content ▸ Install*
(for the showcases, *Choose…*), or `simulean_packs action=install pack=<Pack>`. Everything else — the elements, the general presets, the tutorials — works without them.

| Scene | Shows |
|---|---|
| **Tutorials** (included), in reading order | `Assets/Scenes/Tutorials/` |
| `01_MM1` | The first model: an M/M/1 queue, checked against queueing theory ([validation](docs/guide/validation.md)) |
| `02_ChoiceLogic` | Operating logic: routing by family, a flex cell opened by a reaction, a priority queue with a choice rule — read it in *SimuLean ▸ Model Map* |
| `03_Reactions` | Signals and reactions at their simplest: a buffer that stops its source when full and resumes it when drained |
| `04_Lists` | Lists: prioritised items advertised and pulled by query, and a list that feeds an assembly |
| `05_Workshop` | Shared resources: setups, machinists shared between machines, a crane with its driver, waits with a limit, repairs and preemption |
| **Showcases** (*Showcases* pack) | `Assets/SimuLean.Packs/Showcases/Scenes/` |
| `Automotive_Plant` | Body shop, paint shop, body store and a paced assembly line with sequenced supply and tugger trains |
| `AMR_Warehouse` | A goods-to-person warehouse with shelf-lifting robots, picking stations, replenishment and batteries |
| `Fulfilment_Centre` | An e-commerce fulfilment centre: a tote shuttle store, picking stations, packing, a sorter and dispatch |
| `Container_Terminal` | A ship's call at an automated container terminal: quay cranes, automated vehicles, the yard and the lorry gate |
| `Airport_Baggage` | A day of an airport's baggage hall: check-in, screening, the sorter, make-up and baggage trains for 90 departures |
| `Emergency_Department`, `Surgical_Block` | An emergency department of about 100 patients a day, and a block of twelve theatres with its emergency theatre |
| `Shipyard_Block_Workshop` | A ship block built from plates in three halls, with 108 work orders read from tables |
| **Sector packs** | `Assets/SimuLean.Packs/<Pack>/Scenes/` |
| Healthcare: `Walk_In_Clinic` | A walk-in clinic with two consultation boxes |
| Roads: `Road_Map`, `Europe_Stores`, `Shop_Rounds` | Deliveries on the roads of a map file; lorries between the stores of twelve European cities; rounds with several orders, by a rule or by a planner ([roads](Assets/Docs/Road_Networks.md), [planners](Assets/Docs/Planners.md)) |
| Shipbuilding: `Block_Erection`, `Block_Process` | A hull erected on a slipway from twelve blocks read from a table; a yard that builds a whole ship of 24 blocks, from the panel line to the launch |
| Continuous: `Dairy_Line` | A dairy line, from the milk tankers to the packed bottles |

## Documentation

| | |
|---|---|
| [AGENTS.md](AGENTS.md), [docs/agents/](docs/agents/workflow.md) | Modelling with an AI agent: workflow, the [command reference](docs/agents/commands.md), [errors](docs/agents/errors.md) |
| [docs/guide/](docs/guide/README.md) | The modelling guide: [what each element does](docs/guide/elements.md), [how a model runs](docs/guide/mechanics.md), [results and data](docs/guide/results-and-data.md), [recipes](docs/guide/recipes.md), [validation](docs/guide/validation.md) |
| Topics | [Expressions](Assets/Docs/Expressions.md), [downtime and calendars](Assets/Docs/Downtime_And_Calendar.md), [signals and reactions](Assets/Docs/Signals_And_Reactions.md), [experiments and optimisation](Assets/Docs/Headless_And_Experiments.md), [resources](Assets/Docs/Resource_Primitives.md), [continuous processes](Assets/Docs/Continuous_Processes.md) and [the others](Assets/Docs/) |
| [docs/architecture.md](docs/architecture.md) | The software architecture: engine, Unity layer, headless pipeline, optimisation, agent interface |

## Repository layout

| Folder | |
|---|---|
| `Assets/SimuLean.Net/` | The engine (namespace `SimuLean`; its own assembly, no Unity reference) |
| `Assets/SimuLean.Unity/` | The Unity integration: element wrappers, views, editor window, MCP commands, 3D models |
| `Assets/SimuLean.Optimization/`, `Assets/SimuLean.Experimentation/` | The Optimizer and Experimenter components |
| `Assets/Scenes/` | Example scenes: the `Tutorials/` |
| `Assets/SimuLean.Packs/<Pack>/` | A content pack once installed: its models, prefabs and example scenes |
| `StandaloneTests/` | Headless test suites and the reference models with their baselines (.NET) |
| `Tools/` | The runner `simulean`, the Python module, planners, model authoring (Blender scripts, floor plans), documentation generators |
| `docs/` | Architecture, the modelling guide, the agent documentation |

## Testing

- `powershell -File StandaloneTests/run-all.ps1` — the engine's test suites and the reference models against their
  baselines, without Unity.
- The Unity EditMode tests: *Window ▸ General ▸ Test Runner*, or `simulean_test` through the MCP.

To contribute a change, see [CONTRIBUTING.md](CONTRIBUTING.md).

## License and authors

SimuLean is released under the [GNU GPLv3](LICENSE). Third-party libraries (ExcelDataReader and `System.*` packages,
MIT) are in `Assets/Plugins/SimuLeanDependencies`. The 3D models are generated by the scripts in `Tools/Blender`.

Authors: [Javier Pernas-Álvarez](https://pdi.udc.es/en/File/Pdi/HF9NK) and
[Diego Crespo-Pereira](https://pdi.udc.es/en/File/Pdi/6W6MH), Universidade da Coruña. Contact:
<javier.pernas2@udc.es>.
