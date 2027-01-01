# Continuous processes — tanks, flow stations and pipes

The optional *Continuous* module carries material that **flows** — milk, pulp, a slurry, bulk solids — through tanks
and continuous units, next to the items SimuLean already moves. Rates are constant between events, so a tank fills or
empties at the exact instant it should: no time step, no tolerance to tune. The design and its rules are in
`docs/continuous-library-design.md`; this page is how to build such a model in a scene.

## The elements (SimuLean window ▸ Build ▸ Library ▸ the *Continuous* pack)

| Element | What it is | Its settings |
|---|---|---|
| **Flow Source** | a supply (a milk intake, a reservoir) | Max Rate; Quantity (0 = unlimited); Grade, Campaign |
| **Flow Sink** | a demand (a machine, an effluent) | Max Rate |
| **Tank** | holds material; neither full nor empty, its inflow and outflow are free | Capacity, Unit Factor, Initial Level, Max In / Max Out (0 = no limit), Thresholds; Holding, Initial Grade, Grade Tolerance |
| **Flow Station** | a continuous unit (pasteuriser, washer, filter) | Max Rate, Yield, Hold Up, Second Fraction, Bypass, Consumption |
| **Flow Split** | one stream into several | Mode (Fractions / Priority), Fractions |
| **Flow Merge** | several streams into one | Mode (Free / Ratio / Priority), Ratios; Grade, Grade Tolerance |
| **Flow Discharge** | items become flow: pours each item's quantity, then sends the item on | Quantity Label, Quantity, Mode (At Rate / At Once), Discharge Rate, Grade Label |
| **Flow Batcher** | flow becomes items: collects a batch, sends an item carrying it | Batch Size, Max Rate, Quantity Label, Item Name, Item Prefab, Grade Label |
| **Flow Filler** | flow fills items: fills each container it receives | Fill Rate, Capacity Label, Fill Quantity, Quantity Label, Grade Label |

A tank with no *Max Out* passes as much as the element after it takes: a tank feeding another tank with no *Max In*
(directly, or through a split, a merge or a bypassed unit) moves what it holds into it at once — as much as fits, the
rest stays — and then passes on what it is fed. What moves is counted in both tanks' *flow in* / *flow out* and grades;
a mixed tank takes the blend of what came, a FIFO tank keeps it as a lot behind its own. Give the first one the rate of
its pump (or the second a *Max In*): the model warns about such a pair when it is built, naming both tanks, in the
console, in a run's notes and in `simulean_validate` / `simulean_diagnose`.

Rates are quantity per time unit of the Simulation Clock (litres per second when the clock counts seconds); one model
uses one quantity (litres, tonnes…) — a tank's *Unit Factor* converts its own capacity unit to it.

The elements are listed under the pack's roles: *Flow Source* and *Flow Sink* with the arrivals and exits, the *Tank*
with storage, *Flow Split* and *Flow Merge* with the queues, the others with the stations. The pack is always shown, like Core.

**Presets** (the same pack, or *GameObject ▸ SimuLean ▸ Continuous ▸ <role>*), each with its 3D model: the
pipe fittings *Splitting Tee* (a Flow Split by priority) and *Joining Tee* (a Flow Merge), the *Bottle Conveyor* (a
conveyor for a filler's bottles: a narrow belt with guide rails, bottles single file 0.09 m apart, top 1.0 m), and under
*Examples* the
equipment of a dairy line — *Process Tank* (8 000 L), *Process Silo* (100 000 L, half full), *Pasteuriser* (10 000 L/h,
300 L hold-up, yield 0.995) and *Rotary Filler* (6 000 L/h, 1 L containers unless they carry a `capacity` label).

The presets' models and the example scene are the **Continuous content pack**
(`Assets/SimuLean.Packs/Continuous/`): when it is not installed its presets are greyed and a click offers to install
it (*Library ▸ Pack content ▸ Install*, or `simulean_packs action=install pack=Continuous`); the elements themselves
need no pack.

**Example scene:** *Dairy line* (`Assets/SimuLean.Packs/Continuous/Scenes/Dairy_Line.unity`, copy it from the SimuLean window's Examples):
milk tankers poured into a silo through a Flow Discharge, a pasteuriser, a buffer tank and a rotary filler filling 1 L
bottles, with a level band on the buffer tank kept by two reactions (Set Rate on the pasteuriser); the bottles ride a
Bottle Conveyor to a packing bench where one packer (a team of one operator) puts 12 into a tote (a Combiner), and the
full totes go to Dispatch. Its card gives the results of seed 1.

## Connecting

Use the Connect tool (or Next Elements) as for any element:
- **between two flow elements** the connection carries **material** — a pipe, drawn from the first one's outlet to the
  second one's inlet. A Flow Station's first material connection is its main output, the second its second output
  (rejects, filtrate); a split's are its outputs in order;
- **between an item element and a hybrid one** it carries items: a Source or a station into a **Flow Discharge** or a **Flow
  Filler**, and a Flow Discharge, Flow Filler or **Flow Batcher** on to the next item element.

The tool refuses what does not fit and says why: items into a tank (put a Flow Discharge in between), material into a queue
(a Flow Batcher or Flow Filler), a second inflow into a tank (join streams with a Flow Merge), more outputs than an
element has.

## What you see in Play

- A tank's level rises and falls on its model's sight glass or level indicator, smoothly between events; before the run
  it shows the initial level. The pipes are drawn in the editor too, as soon as two flow elements are connected.
- A Rotary Filler's carousel turns with its fill rate: still when it waits for material or for a container.
- The stack light of the Pasteuriser and the Filler: green while it runs at its own limit, amber when starved, blocked
  or idle, red when stopped.
- Markers ride along each pipe at a speed that follows its rate, and stop when nothing flows.
- The element inspector (click an element) adds its rates in and out against its limit, a tank's level and how full it
  is, what a station holds, and the quantities so far; its Detail tab lists the material connections and their rates.

## Grades and consumables

The material can carry a **grade** (a product type, a recipe, a campaign): give a Flow Source a *Grade*, or a *Campaign*
— lots it supplies in turn, over and over (30 000 L of whole milk, then 20 000 L of skimmed…). The grades then follow the
material through the line:
- a **Tank** keeps them **Mixed** (agitated: its outlet carries the content's blend, which moves toward the new grade by
  the closed form of a perfectly mixed vessel) or **Fifo** (plug flow, a tower or a pipeline: the oldest lot leaves
  first and the new grade reaches the outlet at the exact instant). A mixed tank's outlet is **on spec** for a grade while
  the share of the others is at most its *Grade Tolerance* (1 % by default), **off-spec** in between: at a constant level
  V and rate q, each change-over makes (V / q)·ln((1 − tol) / tol) of off-spec time and V·ln((1 − tol) / tol) of off-spec
  material. *Initial Grade* is the grade of its initial level (empty: the grade of the first material in);
- a **Flow Station**'s hold-up is plug flow (its retention time delays the change-over);
- a **Flow Merge** blends its inputs, judged by its own tolerance, or makes a grade of its own (*Grade*: a recipe);
- a **Flow Discharge** pours the grade of each item (its *Grade Label*, a text label such as `grade = 'cream'`); a
  **Flow Batcher** or **Flow Filler** writes the grade on its items (*Grade Label*, `grade` by default): the batch's one
  grade, else `off-spec` (off-spec material, or more than one grade in the item).

With grades, every flow element also reports `offspec_quantity`, `offspec_time` (its throughput that was off-spec, and
for how long), `grade_changes` (change-overs) and `grade:<name>` (its on-spec quantity of each grade); the inspector
shows its outlet's grade and blend. A line without grades reports none of them.

A Flow Station's **Consumption** lists what it uses per unit it takes in (steam, a chemical, energy): it reports
`consumed:<name>`.

## Recycles, priorities and shared capacity

A network may loop: send a screen's rejects back to a Flow Merge before its feed tank, or a second pass back through a
station. At every event the solver sends as much material as the network can take, as before, and circulates no more
than it needs. Each loop needs a way out (a split or a station's second output leaving it): a loop with none is refused
when the model is built, naming its elements. Grades mix through a loop — exactly when a single tank or station on the
loop holds material, closely (re-solved as the blend moves) when several do.

Every flow element also has:
- **Priority** (higher first): when elements compete for the same material, or for the same room downstream, the
  higher one is served first; equal priorities share. A Flow Split or Flow Merge in *Priority* mode orders its own
  outputs or inputs as before.
- **Capacity Group**, **Group Capacity** and **Group Use**: elements that share one limit (the steam of two
  evaporators, one pump feeding two lines) name the same group, and one of them gives the group's maximum rate; each
  uses *Group Use* of it per unit of its flow (1 by default; kilograms of steam per litre, say), and together they stay
  within it, shared in proportion to what each can take, unless their priorities differ.

The line's throughput always comes first: a priority or a share only chooses among the ways of reaching it, so a shared
capacity goes first to the element that turns it into more output. An element on a loop is served as its loop —
nothing is sent round a loop just to give it a priority or a share.

A line with no loop, no group and no differing priorities is solved exactly as before. The reference model
`continuous_recycle` shows the three: a pulp screen whose second screen's accepts return to the feed, and two
evaporators sharing the steam, one with priority.

## Control and results

Stops, downtime generators and shifts apply to flow elements as to any element (*AfterCurrent* empties a unit first).
Tanks raise `Full`, `Empty` and `LevelReached` (at their thresholds) and every flow element `RateChanged`; reactions act
on them with **Set Rate**, **Set Fractions** and **Bypass** — see `Signals_And_Reactions.md`. Each flow element reports
`flow_in`, `flow_out`, `rate_avg` and `rate_utilisation`, a tank also `level_avg`, `level_min`, `level_max`,
`time_full` and `time_empty`, in every report, export, study and optimisation.
