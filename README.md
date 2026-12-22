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
(`simulean_*`) of the editor's MCP server — without writing code.

- **Engine** (`Assets/SimuLean.Net`): items, buffers, stations, assembly, storage, resources with travel and traffic,
  downtime and calendars, lists, signals and reactions, statistics; no Unity dependency, so a model also runs headless.
- **Unity integration** (`Assets/SimuLean.Unity`): a library of elements and sector packs, 3D views and animation,
  connections drawn in the scene, an inspector per element, a results and charts module, a video recorder.
- **Studies and optimisation**: scenarios × replications with common random numbers and confidence intervals, a genetic
  algorithm and random search over any model parameter, distribution fitting, a results store. Studies and optimisations
  run outside the editor in the runner `simulean` ([Tools/Runner](Tools/Runner/README.md), .NET 10): the same results,
  about 10–25× faster on long runs.
- **Agent interface**: 40 commands that cover the whole modelling cycle, with errors and warnings in every answer and a
  check before every run — see [AGENTS.md](AGENTS.md).

> **Paper.** The design of SimuLean as a simulator for AI agents and its evaluation are described in
> J. Pernas-Álvarez and D. Crespo-Pereira, *Agentic discrete-event simulation for manufacturing system design: an open
> 3D simulator, a benchmark and an industrial case*, arXiv:2611.10602 (2026),
> [doi:10.48550/arXiv.2611.10602](https://doi.org/10.48550/arXiv.2611.10602). To cite the software, see
> [CITATION.cff](CITATION.cff): [doi:10.5281/zenodo.24460337](https://doi.org/10.5281/zenodo.24460337) (all versions; each
> release also has its own DOI on Zenodo).

## Installation

Download the release's source archive (or clone the repository; git is not needed otherwise) and install what you need:

| What | Needed for | How |
|---|---|---|
| **Unity Hub** and **Unity 6.6** (6000.6.4f1, the version in `ProjectSettings/ProjectVersion.txt`) | everything | Install the Hub, then that editor version from it; *Add project from disk* with this folder. The first import takes several minutes. |
| **Unity CLI** (`unity`) | AI agents: it runs the editor's MCP server | It comes with recent versions of the Unity Hub, or see [Unity CLI](https://docs.unity.com/en-us/unity-cli/replace-mcp-server-unity-cli) in Unity's documentation. Check with `unity --version`; `unity mcp configure <client>` writes the server into a client's configuration (Claude, Cursor, VS Code, Windsurf). |
| An **MCP client** (an AI coding agent) | AI agents | Any client that speaks the Model Context Protocol. With Claude Code, the project's `simulean-modeller` skill loads the agent guide. |
| **The runner** `simulean` | studies and optimisation outside the editor, about 10–25× faster on long runs | Nothing to do: on first use the editor downloads the release's prebuilt runner for Windows, macOS (Apple silicon) or Linux (once, about 35 MB, into `SimuLeanRunner/`; switch: SimuLean window ▸ Settings ▸ *Download the runner*). Offline, or after changing the engine, a .NET 10 SDK builds it instead, or the archive `SimuLeanRunner-<version>-<os>.zip` of the release can be unzipped here by hand. Meanwhile studies run inside the editor. |
| **.NET 10 SDK** | building the runner; the headless test suites | From Microsoft's .NET download page. Optional. |
| Python 3 | the full headless test script (`run-all.ps1`) and the documentation generators | Optional. |
| Blender | only to rebuild the 3D models (`Tools/Blender`) | Optional. |

Developed and tested on Windows.

## Quick start

### With an AI agent

1. Open the project in Unity.
2. Add the editor's MCP server to your agent (`unity mcp configure <client>`, or by hand):
   `{"mcpServers": {"unity-editor-mcp": {"command": "unity", "args": ["mcp", "--project-path", "<this folder>"]}}}`.
   The server offers SimuLean's `simulean_*` commands next to Unity's generic editor tools. The `simulean_*` commands
   alone cover the modelling cycle, so you can give the agent the whole server or only those commands (your client's
   tool allow-list).
3. Point the agent to [AGENTS.md](AGENTS.md) — set-up, rules and the documentation it needs. With Claude Code, the
   project's `simulean-modeller` skill loads it.
4. Ask for a model: *"Build a line with a source (exponential arrivals, mean 5 min), a buffer of 10 and two machines
   (triangular 3–4–6 min); run 10 replications of 8 h and report throughput and waiting time."*

### In the Unity editor

1. Open the project, then **Tools ▸ SimuLean ▸ Open SimuLean** (Ctrl+Shift+L).
2. **Library** tab: click or drag elements into the scene (*Elements*: arrivals and exits, queues and conveyors,
   stations, storage, resources; *Tools*: lists, downtimes, logic, data; sector packs on demand).
3. Connect them with the Connect tool (or each element's *Next Elements*), set their parameters in the inspector.
4. Press **Play** to watch it, or run it headless and study it from the **Experiments** tab; read the **Results** tab.

### From code (headless)

The engine needs no Unity. A model is a `SimulationConfig` (built in code, exported from a scene or read from JSON); each element's
settings are typed (one class per element type) and set by path — a path the type does not have fails, naming the closest one:

```csharp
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
```

A bigger buffer delivers more (about 203, 218 and 233 items in 8 h here) at the price of a longer wait (about 1.7,
3.9 and 9.1 min).

## Example scenes

Open them from the SimuLean window (*Models* tab), where each has its card: what it represents, its KPIs with their
expected values, its parameters and assumptions.

The scenes under `Assets/SimuLean.Packs/` come with the **content packs** — the models, prefabs and example scenes of
a sector (*Automotive*, *Healthcare*, *Shipbuilding*, *Ports*), of the *Continuous* module and the *Showcases* — which
are not part of this repository's tree: each release attaches them as `SimuLean-<Pack>-<version>.unitypackage`. Install
one from the SimuLean window (*Library ▸ Pack content ▸ Install*, or *Choose…* to pick showcases: it downloads the archive of your version, checks it
and imports it), or with `simulean_packs action=install pack=<Pack>`. Everything else — the elements, the presets'
logic, the tutorials — works without them.

| Scene | Shows |
|---|---|
| **Showcases** | |
| `Assets/SimuLean.Packs/Showcases/Scenes/AMR_Warehouse.unity` | An AMR goods-to-person warehouse (reference model `amr_warehouse`): shelf-lifting robots on a one-way grid with deadlock avoidance, pod storage, picking stations with put walls calling their pods, replenishment, batteries and chargers; with its tour |
| `Assets/SimuLean.Packs/Showcases/Scenes/Automotive_Plant.unity` | An automotive plant (reference model `automotive_plant`): body shop, paint shop with dip tank, colour bank and oven, a body store with its crane, a paced final assembly line with sequenced supply, kit supply by tugger trains; with its tour |
| **Tutorials**, in reading order | |
| `Assets/Scenes/Tutorials/01_MM1.unity` | The first model: an M/M/1 queue, checked against queueing theory ([validation](docs/guide/validation.md)) |
| `Assets/Scenes/Tutorials/02_ChoiceLogic.unity` | Operating logic: routing by family with a BestScore expression, a flex cell opened by a reaction, a priority pack queue with a choice rule, items coloured by family — see it in *Tools ▸ SimuLean ▸ Model Logic* and in its card's *Scripts / Logic* |
| `Assets/Scenes/Tutorials/03_Reactions.unity` | Signals and reactions at their simplest: a buffer that stops its source when full and resumes it when drained |
| `Assets/Scenes/Tutorials/04_Lists.unity` | Lists: prioritised items advertised and pulled by query, and a list that feeds an assembly |
| `Assets/Scenes/Tutorials/05_Workshop.unity` | Shared resources in a workshop: a lathe with a setup matrix and its setter, machinists shared between machines, a crane that waits for a driver of another team, waits with a limit, repairs and preemption, a results panel |
| **Sector packs** | |
| `Assets/SimuLean.Packs/Healthcare/Scenes/Walk_In_Clinic.unity` | The healthcare pack: a walk-in clinic with two consultation boxes |
| `Assets/SimuLean.Packs/Showcases/Scenes/Shipyard_Block_Workshop.unity` | The shipbuilding pack: a ship block built from plates in three halls — cutting, panel line, sub-blocks, block assembly — with 108 work orders read from tables |

## Documentation

| | |
|---|---|
| [AGENTS.md](AGENTS.md), [docs/agents/](docs/agents/workflow.md) | Modelling with an AI agent: workflow, the [command reference](docs/agents/commands.md), [errors](docs/agents/errors.md) |
| [docs/guide/](docs/guide/README.md) | The modelling guide: [what each element does](docs/guide/elements.md), [how a model runs](docs/guide/mechanics.md), [results and data](docs/guide/results-and-data.md), [recipes](docs/guide/recipes.md), [validation](docs/guide/validation.md) |
| [Assets/Docs/](Assets/Docs/) | Topics: expressions, downtime and calendars, signals and reactions, headless runs and experiments, kitting, optional runtime tools |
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
| `Tools/` | The runner `simulean`, model authoring (Blender scripts, floor plans), documentation generators |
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
