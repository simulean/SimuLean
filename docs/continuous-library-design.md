# Continuous processes — design

> **Status:** decisions agreed; the phases are in §12 — C1a, C1 (engine core), C2 (hybrid elements and control), C3a (the Unity layer), C3b (the dairy example scene, the Library section), C4 (grades and consumables) and C5 / C5b (solver version 2: recycles, shared capacity with uses per unit, priorities) done; the downloadable pack waits for the content packs.
>
> **Goal.** Let a SimuLean model carry material that **flows** — liquids, suspensions, bulk solids — through tanks,
> pipes and continuous process units, **next to and linked with** the discrete items the engine already moves. Typical
> systems: a dairy (tankers → silos → pasteuriser → cleaning in place → filling lines), a pulp line (batch digesters →
> blow tanks → washers, reactors and storage towers → drying machine), beverages, chemicals, bulk handling. The
> questions are the ones the engine already answers for items: throughput, bottlenecks, buffer sizing, the effect of
> stops and failures, sequencing of batches and grades, consumption.

## 1. Principles

1. **Discrete rates, no time step.** Every flow rate is **constant between events**. A tank's level therefore changes
   linearly between events, and the instant it reaches full, empty or a threshold is **computed exactly** and scheduled
   as an event. Rates are recomputed only when something changes (a rate set, a stop, a tank reaching a limit, a batch
   poured in). This fits the next-event `SimClock` unchanged: no integrator, no Δt, no tolerance of its own beyond
   `SimTime` (§5, *Tolerance and chattering*). It is exact for mass balances and cheap (events scale with changes,
   not with time).
2. **The physics stays out.** No pressure, hydraulics, heat transfer or chemistry. A unit is described by what a
   throughput study needs: maximum rate, hold-up, yield and split fractions, consumption per unit. Process quality
   (a kappa, a brightness, a temperature) enters only as tables or expressions the modeller supplies.
3. **One conserved quantity per network, in the modeller's unit.** A network carries one quantity (litres, m³,
   tonnes of dry solids…). A holding element converts its capacity to that unit with its own factor (a tank of
   1 000 m³ at 10 % consistency holds 100 t of fibre). Several components (water + solids + chemicals) are a later
   extension (§10), not part of the core.
4. **Elements, not a parallel world.** Every flow unit is an `Element`: registry, names, `Stop` / `Resume`, downtime
   generators, signals and reactions, the inspector, the parameter catalog and `RunResults` all apply. What is new is
   the **flow connection** (not an `ILink`: no item moves through it) and the **rate solver**.
5. **Hybrid by explicit interface elements.** Items become flow and flow becomes items only through dedicated
   elements (§4), so each side keeps its own rules and statistics.
6. **One build path.** Extract → serialize → rebuild → run as for every element (architecture §3.5): engine handlers,
   Unity extractors, `SimulationConfig` DTOs for the flow connections. Unity components build nothing.
7. **Nothing changes for models without flow.** No event, stream or statistic is added to item-only models; the
   reference baselines stay as they are.


## 2. Concepts

| Concept | Meaning |
|---|---|
| **Flow element** | An `Element` that has flow ports (in / out) and a rate on each. Base class `FlowElement`. |
| **Flow connection** | A directed edge from an out port to an in port. Carries a rate (quantity / time unit). No capacity of its own (a pipe's hold-up is a flow element, §3). |
| **Network** | The connected flow elements and connections of a model. A model may have several. |
| **Segment** | The part of a network between **decoupling points**: tanks that are neither full nor empty. Within a segment every rate is tied to the others; across a decoupling tank inflow and outflow are free. |
| **Rate event** | Anything that may change a rate: a set rate, a stop / resume, a split change, a tank reaching full / empty, a pour starting or ending. It marks the network dirty. |
| **Crossing event** | The predicted instant a tank's level reaches a limit or threshold. Cancelled and rescheduled at every recompute (`EventHandle`). |

## 3. Elements (engine, namespace `SimuLean.Continuous`)

| Element | Parameters | Behaviour |
|---|---|---|
| `FlowSource` | `rate` (max supply; a number, a rate table by period, or unlimited), `quantity` limit | Supplies up to its rate. A finite quantity empties it (a silo, a reservoir). |
| `FlowSink` | `rate` (max demand; number or rate table) | Takes up to its rate (a drying machine, a filling demand, an effluent). |
| `Tank` | `capacity`, `unitFactor` (capacity unit → quantity), `initialLevel`, `maxIn` / `maxOut` rates, `thresholds` (named levels with hysteresis), `mixing` (§9) | Holds quantity. Not full and not empty → decouples its inflow from its outflow. Full → inflow ≤ outflow; empty → outflow ≤ inflow. Raises level signals (§6). |
| `FlowStation` | `maxRate`, `holdUp` (quantity inside when running), `yield` (out / in), optional second output with its fraction (filtrate, rejects), `consumption` (per unit: chemicals, steam, energy), `bypass` (bool) | A continuous unit: washer, filter, screen, pasteuriser, reactor. Full-displacement: what enters pushes the same quantity × yield out. Retention time = `holdUp` / rate (reported, and used for grades in §9). With `bypass` on it passes flow unchanged and does not limit it. |
| `FlowSplit` | `fractions` (fixed, or expressions re-read at rate events), `mode` (`Fractions` / `Priority` / `Overflow`) | Divides one stream into several. `Overflow`: the first output takes what it can, the rest goes on (a tank's overflow, a bypass that opens when the unit is saturated). |
| `FlowMerge` | `mode` (`Free` / `Ratio` / `Priority`) | Joins streams. `Ratio` keeps fixed proportions (a recipe, a dilution). |
| `TransportDelay` *(later)* | `holdUp` or `delay` | A pipeline or belt whose output repeats its input after a delay (the only element that delays quantity, not just properties). |

A reactor in a pumped line is a `FlowStation` (displacement: out = in); a storage tower is a `Tank`; a valve or a
bypass is a `FlowSplit` (or the station's `bypass`) switched by reactions.

## 4. The hybrid interface — items ↔ flow

| Element | Direction | Behaviour |
|---|---|---|
| `Discharge` | item → flow | Receives an item carrying a quantity (label `quantityLabel`, e.g. `mass`), pours it into its out port **at a rate** (`dischargeRate`; a pour time follows from the quantity) or **at once** (a level jump in the tank it feeds). Admits an item only when the tank downstream has room for the whole quantity (`CheckAvailability`), so an upstream station is BLOCKED — the digester that cannot blow into a full blow tank. The item then leaves (to a sink, or back as an empty container through an empties port). |
| `FlowBatcher` | flow → item | Accumulates quantity up to `batchSize`, then creates an item (label = quantity) and sends it on; BLOCKED with its inflow at 0 while the item cannot leave (bales, lots). |
| `FlowFiller` | flow → item | Receives an item (a tanker, a container, a bottle batch), fills it at `fillRate` up to its capacity (label or parameter), sends it on. Pausable by stops. |

The items keep their item statistics (the link layer); the quantity keeps flow statistics (§7). Item properties
(`labels`) carry the grade into and out of the flow (§9).

## 5. The rate solver

**When.** A rate event marks the network dirty; one **recompute** runs per instant, as a zero-delay event after the
events of that instant that are already queued (the same deferral idea as `Element.NotifyUnblock`), so several
changes at one time give one solution.

**What (version 1, acyclic networks).**
1. Integrate every tank to now (level += net rate × Δt) and update its statistics.
2. Find the segments: cut the network at tanks that are neither full nor empty.
3. In each segment, rates are tied by fixed gains (split fractions, yields, merge ratios), so the segment has **one
   free scalar** per independent source. Its value is the largest that meets every limit: source supply, sink demand,
   station `maxRate`, tank `maxIn` / `maxOut`, a full tank's outflow, an empty tank's inflow, stopped elements (0).
   `Overflow` / `Priority` splits and `Free` merges are solved by filling outputs / inputs in order.
4. Set every element's state from what limits it (§7) and raise the rate signals.
5. For every tank with a net rate ≠ 0, schedule its next crossing (full, empty, the next threshold up or down).

**Version 2.** Recycles (rejects returned upstream, filtrate reuse) and several sources competing for a shared
capacity need a small linear programme (maximise the throughput, then a tie-break by priority). The engine has no
numerics library: a dense simplex of its own for a few dozen variables, behind the same solver interface, with
version 1 as its test oracle on acyclic networks.

*As built (C5).* Version 1 stays the solver of an acyclic network with no shared capacity and one priority value, so
those results do not move. Version 2 runs when the network has a loop, a capacity group (members naming one
`CapacityGroup`, its rate given by one member's `GroupCapacity`) or differing element `Priority` values. It is a
lexicographic LP on one variable per connection, each stage kept exactly on the optimal face of the one before: the most
material leaving the origins; element priorities, highest first (the lowest level is the free remainder); priority
splits and merges; empty tanks' pass-through; fair shares (a free merge's outside inputs in proportion to their offer,
a capacity group in proportion to what each member can take); and last the least flow round the loops, so nothing
circulates for nothing. An element on a loop is served as its loop: its priority, and its offer in a group's fair share,
count what the loop exchanges with the rest of the network, never what circulates in it. A group's members may use
it at different rates per unit of their flow (`GroupUse`: steam per litre). Throughput still comes first, so a priority
or a share only chooses among solutions of the same throughput. A loop whose material cannot leave is refused when the network is built, naming its members;
an unbounded stage stops the run naming the elements. Grades through a loop are exact when one member holds material
(a mixed tank with the share α of its inflow that is its own outflow coming back has the closed form of §9 with rates
qi(1 − α) and qo − α·qi; plug flow takes before it adds); through several holders each takes the others' blend at the
start of the interval and the network is re-solved at short intervals while the blends move — an approximation,
conserving every grade. Version 1 is the oracle: the standalone tests run every acyclic test and the acyclic reference
models through version 2 too.

**Tolerance and chattering.** Floating point makes a tank sit "full" with inflow and outflow almost equal, and a
naive solver then schedules crossings microseconds apart forever. Three rules prevent it:
- a **quantity epsilon** per network (relative to the largest capacity): a level within it of a limit *is* at the
  limit, and a net rate within its rate counterpart is zero (no crossing scheduled);
- every threshold has a **hysteresis band** (a rising and a falling level), so a level hovering at a threshold raises
  one signal, not a stream of them;
- a **chattering guard**: more than a bounded number of recomputes at one instant (or crossings closer than the
  epsilon in time) stops the run with a message naming the tank, instead of looping.

**Exactness.** Conservation is checked as an invariant in tests: for every element, in − out − Δcontent = 0 to `SimTime`
tolerance, over every interval between events.

## 6. Control — signals and reactions

No new control language: tanks and flow elements raise **signals** in the existing hub (architecture §3.21), and
**reactions** act on them.
- New signals: `LevelReached` (a named threshold, rising or falling — hysteresis by two thresholds), `Full`, `Empty`,
  `RateChanged` (a flow element's rate crossed zero or its limit).
- New reaction actions: **SetRate** (a source, sink or station's max rate), **SetFractions** (a split), **Bypass**
  (on / off). Existing actions keep working: **Stop** / **Resume** an element, **Release** items (start the next batch
  of a `ReleaseSource` or a gated queue when a tank falls below a level), **SetElementProperty** read by expressions.
- Level-band control (step rates by level ranges) is a preset of reactions, not a controller. Continuous PI control is
  out of scope (it would break principle 1).

## 7. Statistics and results

A **third statistics source**, beside the link layer (items) and the state / list trackers: the **flow tracker** of
each flow element, updated only at recomputes and tank integrations.
- Quantity in / out (exact integrals of piecewise-constant rates), mean rate, rate utilisation (mean rate / max rate).
- Tank level: time-weighted mean (levels are piecewise **linear**: the integral of a segment is exact with the
  trapezoid rule), minimum, maximum, time full, time empty, threshold crossings.
- States through `SetState` (one tracker as for every element): `RUNNING` (at its own limit), `STARVED` (limited
  upstream), `BLOCKED` (limited downstream), `IDLE` (rate 0, nothing to do), `STOPPED` / downtime states. Tanks:
  `FULL`, `EMPTY`, `NORMAL`.
- Consumption totals per element and consumable (rate × dose).
- Read only through `RunResults.Capture` with new `ResultMetrics` names (`flow_in`, `flow_out`, `rate_avg`,
  `rate_utilisation`, `level_avg`, `level_min`, `level_max`, `time_full`, `time_empty`, `consumed:<name>`), so reports,
  exports, Studies, the optimiser and baselines get them with no special case. The CLAUDE.md "two sources" rule becomes
  three; architecture §3.7 / §3.11 are updated with the code.

## 8. Engine integration points

- **Stops.** `Element.Stop` on a flow element is a rate event: its limit becomes 0 while the stop blocks it. Downtime
  generators (MTBF / MTTR, timetables, shifts, repair crews) apply unchanged. `Immediate` sets the element's rate to 0
  at once, keeping its hold-up. `AfterCurrent` means **drain first**: the inlet closes, the outlet keeps running until
  the hold-up is out, then the element stops (emptying a pasteuriser or a washer before cleaning or maintenance); on a
  `Tank` it drains to empty. A `Discharge` or `FlowFiller` keeps the item-side meaning (finish the pour / the fill).
- **`ScheduleWork`.** Crossing events are predictions, not work: they use `ScheduleEvent` and are cancelled at each
  recompute. A pour, a batch or a fill of the hybrid elements is a quantity moving at a solved rate, so its end is a
  crossing too (built in C2): a stop pauses it by setting the rate to 0, and an AfterCurrent stop waits for it as work in
  hand — the effect `ScheduleWork` would give, without a second clock for one quantity.
- **The run monitor.** A network running at constant rates may have **no pending event** (no tank heading to a
  limit). The clock would raise `Idle` and the monitor report an empty or stalled model. The flow networks register as
  activity: while any rate is > 0 the model is not idle, and `StopWhenEmpty` waits for every tank and station to be
  empty and every rate 0. This is the one change to the clock's surroundings and needs its own tests.
- **Warm-up.** Flow trackers implement `IWarmupStatistics` (levels carry on from their current value).
- **Random streams.** Rates and fractions drawn from samplers use the element's own stream
  (`AssignRandomStream`), as every sampler; an item-only model draws nothing more.
- **Parameter catalog.** Every new key decided by its type or `[Setting]` kind (rate tables `NumberList`, fractions
  `Numbers`, mode `Choice`, thresholds as records); the conformance suite covers the new elements before they are done.
- **Assembly and registration — an optional module from day one.** The module must be removable without touching the
  core, so it is never extracted later:
  - engine part in `Assets/SimuLean.Continuous/Engine/` with its own `SimuLean.Continuous.asmdef`, referencing only
    `SimuLean.Net`, no Unity; Unity part in `Assets/SimuLean.Continuous/Unity/` (and `Editor/`), with its own asmdef
    once the Unity layer has one (until then, an isolated folder nothing in the core references);
  - **no core reference to the module**: its handlers and extractors register by discovery (a provider interface or
    attribute scanned over the loaded assemblies, as `Rules/ChoiceRules` scans for rules), not in the static
    `ElementHandlerRegistry.CreateDefault()` / `ElementExtractorRegistry.CreateDefault()` lists;
  - its metrics register with `ResultMetrics` / `RunResults` through the same kind of provider (they are a closed set
    today);
  - the conformance suite and `ParameterCatalogTests` walk the registered handlers, not a fixed list; the runner's
    engine fingerprint includes the engine modules present;
  - own tests: `StandaloneTests/continuoustests` with its own props (today `Engine.props` compiles only
    `Assets/SimuLean.Net/**`), an EditMode test assembly, its own art under `Assets/SimuLean.Continuous/Art`.

  The first three seams (discovery registration, open metric set, conformance over registered handlers) are a small
  preliminary phase **C1a** of their own, useful beyond this module: they are what any downloadable pack needs. The
  module-aware gate (per-module standalone tests, the runner fingerprint) waits until a module is downloadable.

## 9. Grades and properties (C4)

The flow carries **lots**: quantity + labels (grade, campaign, origin). Each holding element keeps its content as lots.
- **FIFO** (a tower in plug flow, a pipeline): the outlet takes the oldest lot; the instant a lot boundary reaches the
  outlet is computable → an event where the output's labels change.
- **Mixed** (an agitated tank): the outlet carries the content's blend. For one minority lot the outlet fraction
  follows a closed form under constant rates (exponential when level is constant, a power law of the volume ratio
  otherwise), so the instant it falls below a tolerance is again an exact event — off-spec quantity and transition
  time come out without a time step.
- Hybrid elements carry labels across: a `Discharge` makes a lot from the item's labels, a `FlowBatcher` / `FlowFiller`
  writes the lot labels (or the blend fractions) onto the item.

As built (C4; architecture §3.27): the grade is one text per lot; a network carries grades only when an element names
them (a source's grade or campaign, a discharge's grade label, a merge's own grade, a tank's initial grade), so models
without grades are unchanged. **Spec** is judged where grades blend — a mixed tank or a merge without a grade of its own,
on spec for its leading grade while that share ≥ 1 − its `gradeTolerance` (default 1 %) — and kept by the lots and items
downstream. At a constant level the transition is off-spec for (V / q)·ln((1 − tol) / tol) and makes
V·ln((1 − tol) / tol) of off-spec material; the standalone tests check these and the power law of a filling or draining
tank. A batch or container with more than one grade, or with off-spec material, is labelled `off-spec`. A mixed holder fed
by another mixed holder's transition takes its feed's mean blend over each interval (exact by grade, shape approximated).
Consumables: a `FlowStation`'s `consumption` (name, per unit in) reports `consumed:<name>`.

## 10. Out of scope (for now)

Several components per stream (water, solids, chemicals with their own balances); pressure and hydraulics; heat and
temperature dynamics; continuous controllers. **Continuous item state** (an item's temperature cooling between a
furnace and a press, forging-style) is a separate feature with the same principle — a property with a closed-form
evolution and an exact crossing event — and gets its own design.

## 11. Decisions (agreed)

| # | Decision | Proposal |
|---|---|---|
| D1 | Name of the module and pack | **Continuous** everywhere: namespace and assembly `SimuLean.Continuous`, library module and pack *Continuous*. "Flow" is taken by the item vocabulary (`FlowBuilders`, milk-run flows) and "Process" by `processBy`, process teams and process times. |
| D2 | Quantity model | One quantity per network, per-element unit factor (principle 3 of §1). |
| D3 | Solver scope of the first phase | Acyclic networks (version 1); recycles, shared capacity and priorities with version 2 (C5), which runs only where needed so version 1's results stand. A loop with no way out fails the build naming its elements (§5). With one quantity per network (fibre, milk), real recycles are rare: counter-current washing recirculates filtrate, not the carried quantity. |
| D4 | Statistics | A third source, the flow tracker (§7); CLAUDE.md and architecture updated in the same change. |
| D5 | `AfterCurrent` on flow elements | Drain first: close the inlet, let the hold-up out, then stop (§8); item meaning kept on hybrid elements. |
| D6 | A pour into a tank | Both: at a rate (default) or at once. |
| D7 | Packaging | An optional code module: own folder and asmdef, registered by discovery, no core reference (§8). Distributed with the core at first; downloadable once the packs are (sector art and scenes are ~75 % of the repository size, the code ~1 %). C1a builds only the seams the module needs to exist (discovery, metrics, conformance); the module-aware gate comes with downloadability. |
| D8 | Example scene | A generic dairy (clear to any reader, nothing confidential); a pulp-line preset set as a second example, with invented numbers. |
| D9 | Tolerance and chattering | A quantity epsilon per network, hysteresis bands on every threshold, a chattering guard that stops the run with a message (§5). |

## 12. Phases

| Phase | Content | Done when | Size |
|---|---|---|---|
| **C0** | No engine change: a case modelled with today's items (quantity in parcels, tanks as capacity-limited queues, units as servers, splits by probability, stops by downtime). | It answers the first throughput / buffer question of a case, and gives a reference for C1. | small |
| **C1a** | Module seams: handler / extractor discovery, module metrics in `ResultMetrics`, conformance and catalog over registered handlers. | An empty test module registers, runs headless and passes conformance with no core edit; every baseline unchanged. | small-medium |
| **C1** | Engine core: `FlowElement`, flow connections and their config DTOs, `Tank`, `FlowSource`, `FlowSink`, `FlowStation`, `FlowSplit`, `FlowMerge`; solver version 1; crossing events; stops; the run monitor; flow tracker and `ResultMetrics`; handlers. | Standalone tests with analytic answers (fill / drain times, two tanks in series with a stop, split balances, conservation invariant), two reference models with baselines, conformance passes. | large |
| **C2** | Hybrid and control: `Discharge`, `FlowBatcher`, `FlowFiller`; level / rate signals; `SetRate` / `SetFractions` / `Bypass` actions. | A batch-to-continuous reference model (batches poured into a buffer feeding a continuous line), reactions tested, a recipe in the agent guide. | medium |
| **C3** (C3a: the code; C3b: the example scene and the pack) | Unity: wrappers and extractors, flow ports and connection editing, views (tank level, pipe animation by rate, colour by grade), inspector contributor, the Continuous pack and presets, the example scene, MCP vocabulary and commands, user guide. | The example scene runs in the scene and headless with the same results; EditMode tests; the agent topic module. | large |
| **C4** | Grades and consumption: lots, FIFO / mixed holding, label hand-over on hybrid elements, consumables. | Transition time and off-spec quantity checked against the closed forms. | medium-large |
| **C5** | Solver version 2 (LP): recycles, shared capacity, priorities. | Same results as version 1 on every acyclic test; recycle reference model. | medium |
