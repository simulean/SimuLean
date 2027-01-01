<h1>
  <img src="docs/images/wiki-banner.png" alt="SimuLean, by Javier Pernas-Álvarez and Diego Crespo-Pereira, Universidade da Coruña" width="100%">
</h1>

[![CI](https://github.com/simulean/SimuLean/actions/workflows/standalone-tests.yml/badge.svg)](https://github.com/simulean/SimuLean/actions/workflows/standalone-tests.yml)
[![Release](https://img.shields.io/github/v/release/simulean/SimuLean)](https://github.com/simulean/SimuLean/releases/latest)
[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)
[![Unity 6.6](https://img.shields.io/badge/Unity-6000.6.4f1-black?logo=unity)](ProjectSettings/ProjectVersion.txt)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet)](Tools/Runner/README.md)
[![arXiv](https://img.shields.io/badge/arXiv-2611.10602-b31b1b.svg)](https://doi.org/10.48550/arXiv.2611.10602)
[![DOI](https://zenodo.org/badge/DOI/10.5281/zenodo.24460337.svg)](https://doi.org/10.5281/zenodo.24460337)

**Build your system in 3D, whatever it is, watch it work, and find out what happens if you change it.**

A factory, a warehouse, a hospital, a port, an airport, a shipyard, the lorries of a region… Wherever things arrive, wait, move and are worked on, you can model it.
SimuLean is a free and open-source discrete-event simulator, built to be modelled by AI agents — and by people. You build the model by hand, or describe it to an AI that builds it with you.
You do not have to program, although you can.

| ![Automotive plant showcase](docs/images/automotive-plant.webp) | ![AMR goods-to-person warehouse showcase](docs/images/amr-warehouse.webp) |
|---|---|
| *Showcase — an automotive plant* | *Showcase — an AMR goods-to-person warehouse* |

## Where do I start?

The **[wiki](https://github.com/simulean/SimuLean/wiki)** is the way in, in English and in [Spanish](https://github.com/simulean/SimuLean/wiki/Inicio).

| You | Your way in |
|---|---|
| **I teach** | [Install](https://github.com/simulean/SimuLean/wiki/Install) it and do [your first hour](https://github.com/simulean/SimuLean/wiki/Your-First-Hour). Then [Teaching](https://github.com/simulean/SimuLean/wiki/Teaching-with-SimuLean): course plans, practicals with their solutions, and the class itself |
| **I study** | [Install](https://github.com/simulean/SimuLean/wiki/Install), [your first hour](https://github.com/simulean/SimuLean/wiki/Your-First-Hour), and then the [learning path](https://github.com/simulean/SimuLean/wiki/Learning-Path): tutorials inside the program, from easy to hard |
| **I want an AI to build it with me** | [Install](https://github.com/simulean/SimuLean/wiki/Install), [connect it](https://github.com/simulean/SimuLean/wiki/Connect-an-AI), and [build a model with it](https://github.com/simulean/SimuLean/wiki/Build-a-Model-with-an-AI), with the way to check what it does |
| **I research** | [Research](https://github.com/simulean/SimuLean/wiki/Research): results that others can repeat, your own algorithms, Python, how to cite |
| **I develop** | [Developers](https://github.com/simulean/SimuLean/wiki/Developers): the commands, the engine in C#, new elements, a version of your own. Here, [from C#](#from-c-without-unity) and [from Python](#from-python) |

A question, an idea or a class to tell us about? The [forum](https://github.com/simulean/SimuLean/discussions), in English or in Spanish.

## What it has

SimuLean is an engine in C# with a 3D modelling environment in Unity. Its models are built, checked, run, studied and optimised either in the Unity editor or by an AI agent through
**domain commands** (`simulean_*`) of the editor's MCP server (the connection through which an agent uses the editor) — without writing code.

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
- **Teaching**: 15 [tutorials](#tutorials) inside the program, and the *Education* pack, five practicals with their solutions, in English and in Spanish.
- **Agent interface**: some 50 commands that cover the whole modelling cycle, with errors and warnings in every answer and a
  check before every run — see [AGENTS.md](AGENTS.md).

> **Paper.** The design of SimuLean as a simulator for AI agents and its evaluation are described in
> J. Pernas-Álvarez and D. Crespo-Pereira, *Agentic discrete-event simulation for manufacturing system design: an open
> 3D simulator, a benchmark and an industrial case*, arXiv:2611.10602 (2026),
> [doi:10.48550/arXiv.2611.10602](https://doi.org/10.48550/arXiv.2611.10602). To cite the software, see
> [CITATION.cff](CITATION.cff): [doi:10.5281/zenodo.24460337](https://doi.org/10.5281/zenodo.24460337) (all versions; each
> release also has its own DOI on Zenodo).

## Installation

No programming is needed. This is the short version; the wiki has it [step by step](https://github.com/simulean/SimuLean/wiki/Install), with what to do if something goes wrong.

1. Download *Source code (zip)* from the [latest release](https://github.com/simulean/SimuLean/releases/latest) and unzip it in a folder with a short path, such as `C:\SimuLean` (or clone the repository).
2. Install the [Unity Hub](https://unity.com/download). It asks for a Unity account and a licence.
3. In the Hub, install the editor **6000.6.4f1** (Unity 6.6), this exact version; if it is not in the list, it is in Unity's
   [download archive](https://unity.com/releases/editor/archive).
4. In the Hub, *Add project from disk*, choose the unzipped folder and open it. The first time takes several minutes.
5. When the editor opens, its menu bar has a **SimuLean** menu: go on with the [quick start](#quick-start).

The rest is for some uses only:

| What | Needed for | How |
|---|---|---|
| **Unity CLI** (`unity`) | AI agents: it runs the editor's MCP server | On Windows `winget install Unity.CLI`; on macOS (14 or later) and Linux `curl -fsSL https://unity.com/install.sh \| bash`. More in [Unity's documentation](https://docs.unity.com/en-us/unity-cli/use-unity-cli). Check with `unity --version`. |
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

**The first time**, *SimuLean ▸ Tutorials ▸ First Model*: in about ten minutes you build a small line with a queue and a machine, watch it run, read its
results and answer a question with an experiment. It can be left and taken up later. More [tutorials](#tutorials) go on from there.

**To see a finished model**, *SimuLean ▸ Open SimuLean* (Ctrl+Shift+L), *Models ▸ Tutorials*: press *See it finished* on a tutorial, then Unity's **Play** button.

**To build your own**:

1. *SimuLean ▸ New Model…*
2. *Build* tab of the SimuLean window: drag elements into the scene (*Elements*: arrivals and exits, queues and conveyors,
   stations, storage, resources; *Tools*: lists, downtimes, logic, data).
3. Connect them with *Connect* in the bar of the scene, and set their parameters in the Inspector.
4. Press **Play** to watch it, or compare alternatives without watching from the *Experiments* tab; the *Results* tab shows what came out.
5. To send it, *SimuLean ▸ Export Model…* makes one file of it, and *SimuLean ▸ Open Model File…* opens the one that you get.

The [modelling guide](docs/guide/README.md) goes on from here, with a table for those who come from another simulator.

### With an AI agent

1. Open the project in Unity and leave it open: the agent works through the open editor.
2. Connect the agent:
   - **Claude Code** (the terminal, or the *Code* tab of the desktop app): open it in the project's folder and accept the server `unity-editor-mcp`. The project
     brings it, in its `.mcp.json`, with the SimuLean commands and Unity's `recompile`, and nothing else.
   - **Another agent**: `unity mcp configure <client> --project-path "<project folder>"` (`unity mcp configure --list` shows the names), or by hand, with the full path of the
     folder: `{"mcpServers": {"unity-editor-mcp": {"command": "unity", "args": ["mcp", "--project-path", "<project folder>", "--tools", "simulean_*,recompile,recompile_status"]}}}`.
3. Restart the agent and ask it to call `simulean_types`: if it lists the elements (Source, Queue…), it is connected.
4. Tell it to read [AGENTS.md](AGENTS.md): set-up, rules and the documentation it needs. With Claude Code, the
   project's `simulean-modeller` skill loads it.
5. Ask for a model: *"Build a line with a source (exponential arrivals, mean 5 min), a buffer of 10 and two machines
   (triangular 3–4–6 min); run 10 replications of 8 h and report throughput and waiting time."*

Without `--tools` (what `configure` writes) the server also offers Unity's generic editor tools, which can delete files, close the editor or run code. The modelling cycle
does not need them. The set-up step by step, for those who have never used a terminal: [Connect an AI](https://github.com/simulean/SimuLean/wiki/Connect-an-AI). Before you trust a model that an AI has built, [check it](https://github.com/simulean/SimuLean/wiki/Build-a-Model-with-an-AI#4-check-the-model).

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

## Tutorials

Made for teaching, and to learn alone: you build the model while a card in the scene says what to do. They are in *Models ▸ Tutorials* of the SimuLean window and in *SimuLean ▸ Tutorials*, from less to more, about ten minutes each.
*Start* follows one; *See it finished* opens the model it ends with.

| Tutorial | You learn to |
|---|---|
| **Basic** | |
| *First Model* | Build a small line, watch it, and answer a question with an experiment |
| *Simulation against Theory* | Check a queue against its formula, with warm-up and a confidence interval, and see why one run is not an answer |
| *Decisions* | Label the items, send each kind its own way, and let the urgent ones go first |
| **Intermediate** | |
| *Design of Experiments* | Compare two proposals, alone and together, and tell a real difference from luck |
| *Signals and Reactions* | Stop a supply when its buffer is full, and start it again when it is drained |
| *Lists* | Let machines choose their work from a shared list, and feed an assembly from another |
| *Shared Resources* | Share a team between two machines, and find out how many people it needs |
| *Setups and Sequencing* | Decide in which order a machine takes its work when each change of colour costs time, and compare the rules by more than one measure |
| *Layouts* | Put the machines of a line in another place, keep both layouts in one model, and compare them in an experiment |
| *Vehicles and Network* | Draw the tracks of a small warehouse, put vehicles on them and find out how many it needs |
| *Input Data* | Read the orders of a day from a file, fit a distribution to measured times, and see what the average hides |
| *Failures and Shifts* | Stop machines with failures and a shift, see what each costs, and protect the line with a buffer |
| **Advanced** | |
| *Roads from a Map* | Bring in the roads of a map file, send lorries over them, and compare the shortest way with the fastest |
| *Connect a Planner* | Let a planner decide the rounds of the vehicles, compare it with a simple rule, and see where one of your own goes |
| *Optimisation* | Put a price on machines and lost orders, search for the best, and check it on other days |

## Example scenes

Open them from the SimuLean window (*Models ▸ Examples*), where each has its card: what it represents, its KPIs with their
expected values, its parameters and assumptions.

They come with the **content packs**, the models, prefabs and example scenes of a sector (*Automotive*, *Healthcare*,
*Shipbuilding*, *Ports*, *Airport*, *Roads*), of the *Continuous* module, the *Showcases* and the practicals of the *Education* pack, which are downloaded apart: SimuLean window ▸ *Build ▸ Library ▸ Pack content ▸ Install*
(for the showcases, *Choose…*), or `simulean_packs action=install pack=<Pack>`. Everything else — the elements, the general presets, the tutorials (but *Roads from a Map*, which needs *Roads*) — works without them.

| Scene | Shows |
|---|---|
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
| Education: `Packing_Hall_Start`, `Routing_Rules_Start`, `Push_and_Pull_Start`, `Constant_WIP_Start` | The start models of four practicals. The pack holds five practicals for a course of simulation or operations: a statement for the student and, apart, the solution with its model, its figures and a marking guide. Begin with its `README.md` |

## Documentation

| | |
|---|---|
| [Wiki](https://github.com/simulean/SimuLean/wiki) | The way in: install, your first hour, working with an AI, teaching, research, development. Its pages are in [docs/wiki](docs/wiki/Home.md) |
| [Versions](https://github.com/simulean/SimuLean/wiki/Versions), [CHANGELOG](CHANGELOG.md) | Bringing your models to a new version, and what each one changes |
| [AGENTS.md](AGENTS.md), [docs/agents/](docs/agents/workflow.md) | Modelling with an AI agent: workflow, the [command reference](docs/agents/commands.md), [errors](docs/agents/errors.md) |
| [docs/guide/](docs/guide/README.md) | The modelling guide: [what each element does](docs/guide/elements.md), [how a model runs](docs/guide/mechanics.md), [results and data](docs/guide/results-and-data.md), [recipes](docs/guide/recipes.md), [validation](docs/guide/validation.md) |
| Topics | [Expressions](Assets/Docs/Expressions.md), [downtime and calendars](Assets/Docs/Downtime_And_Calendar.md), [signals and reactions](Assets/Docs/Signals_And_Reactions.md), [experiments and optimisation](Assets/Docs/Headless_And_Experiments.md), [resources](Assets/Docs/Resource_Primitives.md), [continuous processes](Assets/Docs/Continuous_Processes.md) and [the others](Assets/Docs/README.md) |
| [docs/architecture.md](docs/architecture.md) | The software architecture: engine, Unity layer, headless pipeline, optimisation, agent interface |

## Repository layout

| Folder | |
|---|---|
| `Assets/SimuLean.Net/` | The engine (namespace `SimuLean`; its own assembly, no Unity reference) |
| `Assets/SimuLean.Unity/` | The Unity integration: element wrappers, views, editor window, MCP commands, 3D models |
| `Assets/SimuLean.Optimization/`, `Assets/SimuLean.Experimentation/` | The Optimizer and Experimenter components |
| `Assets/Scenes/` | The empty scene that the project opens with |
| `Assets/SimuLean.Packs/<Pack>/` | A content pack once installed: its models, prefabs and example scenes |
| `StandaloneTests/` | Headless test suites and the reference models with their baselines (.NET) |
| `Tools/` | The runner `simulean`, the Python module, planners, model authoring (Blender scripts, floor plans), documentation generators |
| `docs/` | Architecture, the modelling guide, the wiki, the agent documentation |

## Testing

- `powershell -File StandaloneTests/run-all.ps1` — the engine's test suites and the reference models against their
  baselines, without Unity.
- The Unity EditMode tests: *Window ▸ General ▸ Test Runner*, or `simulean_test` through the MCP.

To contribute a change, see [CONTRIBUTING.md](CONTRIBUTING.md).

## Help

- **How do I…?** Ask in the [forum](https://github.com/simulean/SimuLean/discussions), in English or in Spanish.
- **It does something wrong**: open an [issue](https://github.com/simulean/SimuLean/issues).
- What to look at first, and what to send: [Help and community](https://github.com/simulean/SimuLean/wiki/Help-and-Community).

## License and authors

SimuLean is free: to teach, to study, to research and to work in a company. It is released under the [GNU GPLv3](LICENSE): you may change it and share it, under the same licence and with the source code.
In return, please cite the paper [above](#what-it-has).

Third-party libraries (ExcelDataReader and `System.*` packages,
MIT) are in `Assets/Plugins/SimuLeanDependencies`. The 3D models, by the same authors, are generated by the scripts in `Tools/Blender`.
The texts and diagrams of the practicals in the *Education* content pack are under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)
instead, so that a lecturer can change them and share them giving credit; the pack's models stay under the GPLv3.

Authors: [Javier Pernas-Álvarez](https://pdi.udc.es/en/File/Pdi/HF9NK) and
[Diego Crespo-Pereira](https://pdi.udc.es/en/File/Pdi/6W6MH), Universidade da Coruña. Contact:
<javier.pernas2@udc.es>.
