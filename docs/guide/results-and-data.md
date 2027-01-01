# Results and data

What each statistic means, how to name it in a study, and where SimuLean keeps data and results. ⚠ marks what often
surprises.

## What the statistics mean

**Flow** (from the item movements between elements):

| Statistic | Meaning |
|---|---|
| `input`, `output` | Items that entered / left the element in the observed period (after the warm-up) |
| `content`, `content_avg`, `content_max` | Items inside now / time-weighted average / maximum |
| `stay_avg`, `stay_std`, `stay_min`, `stay_max`, `stay_count` | Time from entry to exit, recorded **when the item leaves** (items still inside are not counted); it includes waiting, blocked and stopped time; an item that passes straight through counts 0 |
| `last_entry`, `last_exit` | Times of the last entry / exit |
| `stay_p90`, `stay_p95` | A Queue's only: the 90th and 95th percentiles of its stays (its wait, zero waits included); a Queue keeps every stay for it (8 bytes per item) |
| `tis_avg`, `tis_std`, `tis_min`, `tis_max`, `tis_p90`, `tis_p95` | A Sink's only: time in system of the items it received — each one's age as it entered (now − its creation time), recorded at the entry and restarted at the warm-up; 0 before the first item |

⚠ A Sink's `content` is the cumulative count it received; its `stay_avg` is 0 and its utilisation ≈ 1 (always
receiving): not KPIs — its time in system is `tis_avg` / `tis_p90` (built in: the same as a tally `tis = age` on it; a
tally is still the way to split it by a label). A Source has no content and no stays. A Combiner
counts its main items only.

**States and utilisation**

| Statistic | Meaning |
|---|---|
| `state:NAME` | Share of the observed time in that state (`IDLE`, `PROCESSING`, `BLOCKED`, `WAITING_FOR_RESOURCE`, `SETUP`, `WAITING_FOR_REPAIR`, `BREAKDOWN`, `STOPPED`, `SCHEDULED_DOWN`, `OFF_SHIFT`…; a team's members also `CHARGING`, `HELD`, `TRAFFIC_WAIT`…). With several slots, the busiest slot's state (`PROCESSING` while any slot works), so `state:PROCESSING` ≥ `utilization` |
| `utilization` | Share of the observed time in PROCESSING. Stopped time counts as not processing (it is in the total, not in the busy part). Multi-Server, Combiner and Erection Dock: the mean over their slots |
| `utilization_onshift` | Utilisation over the time on shift (when the element has a shift) |
| `stops` | Stops started in the observed period |

A Queue's utilisation is the share of time it is not empty (PROCESSING + BLOCKED; BLOCKED while none of its items can
leave). A resource's utilisation counts
travelling, loading, held and waiting time as busy.

**Resources, lists, downtimes, reactions**

| Scope | Statistics |
|---|---|
| Team (`team:T.…`) | `members`, `utilization` (mean of the members), `served`, `tasks`, `request_wait_avg`, `request_wait_std`, `requests_waiting_avg` |
| Member (`resource:R.…`) of a team that travels | `distance_loaded`, `distance_empty` (distance driven with / without a load; walks home and to parking are empty), `empty_trips` (moves without a load); with batteries also `charge_avg` / `charge_min` (the time-weighted mean / lowest charge, a fraction of the capacity), `charges` (charges begun), `energy_used`, `state:CHARGING` |
| Team that travels / with batteries | the members' sums `distance_loaded`, `distance_empty`, `empty_trips`; with batteries `charge_avg` (the members' mean), `charging_avg` (members charging at once on average — compare it with the number of chargers) and `charges`. A team without batteries reads `charges` and `charging_avg` as 0 and `charge_avg` as NaN |
| Team with a planner | `plans` (plans asked for), `served_outside_plan` (tasks the team gave by itself: waiting longer than the *Longest Wait*, also for want of a free member, or no plan at that moment), `plan_changes` (tasks a plan gave to another member than the plan before), `plan_dropped` (tasks that were over, or given, when a plan that takes time took effect), `prediction_error_avg` (mean difference between when a task was expected to end and when it did). The *Planners* sheet of the export says which planner each run used and the real time spent waiting for it |
| Team whose work has due times (`transportBy.dueTime`, `processBy.dueTime`) | `due_done` (such work that ended), `late_done` (after its due time), `tardiness_avg` (by how much, over all of it: 0 for work on time), `tardiness_max`; and, not in these four, `late_open` (such work past its due time that has not ended: waiting, on the way or at work when the run ends) |
| Team with a *Capacity* | `rounds` (trips that ended; a trip with one load is one too), `round_loads_avg` (loads in each), `round_fill_avg` (the most carried in the trip, as a fraction of the capacity), `round_time_avg` (from when the trip was given to its last delivery) |
| List (`list:L.…`) | `pushed`, `pulled`, `content`, `content_avg`, `content_max`, `wait_avg`, `wait_std`, `pending_pulls_avg`, `field:F:push_avg|pull_avg|pull_max` |
| Downtime | `stops`, `downtime_total` (time actually stopped in the observed period, a stop still running counted up to the end; an `AfterCurrent` stop from the end of the job in hand — the target's time in the stop's state), `downtime_scheduled` (the stop time as scheduled: each stop's planned duration; equal for `Immediate` stops) |
| Reaction (`reaction:R.…`) | `fired`, `not_met`; with a *Wait For Signal* also `waiting` (still waiting at the end) and `timed_out` |
| Erection Dock (element) | besides the element statistics: `blocks_erected`, `steel_erected`, `hulls_erected`, `starved_time` (a begun hull waiting for its next block) |
| Storage System / Rack (element) | besides the element statistics: `putaways` (loads placed in a lane), `retrievals` (loads retrieved), `relocations` (loads moved aside to reach another, or moved to another lane by `Relocate`), `occupancy` (`content_avg` over the total lane capacity, 0–1); with a work sequence also `moves` (retrieve and store steps done), `dual_cycles` (stores whose crane came straight from a retrieve), `hatch_moves` (relocate steps) and `ship_turn` (the time to the end of the last step; NaN until then) |
| Picking Station with source containers (element) | `picks` (pieces picked), `pick_lines` (order lines completed), `source_containers` (containers presented), `face_turns` (turns to a line's face), `lines_per_presentation` (order lines per container presented) |
| Model (`model.…`) | `end_time`, `makespan` (the last entry into an element without outputs, or the last item kept), `deadlocked`, `deadlock_time`, `stalled`, `stall_time`, `no_progress_time`, `empty_time`, `finish_time`, `stopped`; the model's own KPIs `kpi:name` |

**Of one kind of element or of one option.** They exist only where the element or the option does:

| Where | Statistics |
|---|---|
| A station with setups | `setups`, `setup_time`, `setup_time_avg` |
| A wait with a *Max Wait* | `timeouts`, and by kind `timeouts:queue`, `timeouts:resource`, `timeouts:list_pull` |
| A Source whose *On stop* is *Lose* | `lost_arrivals` |
| Work that can be taken from its people (*Preemption*) | `interruptions`, `interrupted_time`, `interrupted_time_avg` of the station; `preemptions`, `interruptions` of the team |
| A downtime with a repair crew | `repairs`, `repair_waits`, `repair_wait_avg`, `repair_time_avg` |
| Paced Line | `index_count`, `line_stops`, `line_stop_time`, `work_stops`, `work_stop_time`, `empty_pitches`, `starved_time`, `fitted`, `mismatches`, `call_offs` |
| Resequencing Bank | `sequence_adherence`, `released_in_sequence`, `out_of_sequence`, `group_runs`, `group_run_avg` |
| Sequencing Station | `carriers`, `pieces`, `gaps`, `stockouts`, `stockout_time`, `order_wait_avg`, `order_wait_max`, `lot_wait_avg`, `orders_waiting_avg` |
| Separator, Line-Side Unpacker | `released`, `carriers_emptied`, `split_copies`; of the unpacker also `pieces_avg`, `pieces_min`, `pieces_max` |
| Pick Face | `pieces`, `stockouts`, `loads_received`, `loads_ordered`, `carriers_emptied` |
| Base-Stock Replenisher | `trucks_ordered`, `trucks_received`, `trucks_unloaded`, `loads_released`, `lead_time_avg`, `lead_time_max`, `unload_time_avg`, `consumed`, `backlog` |
| Milk Run | `tours`, `tour_time_avg`, `tour_time_max`, `departure_wait_avg`, `delivered`, `empties_returned`, and the four parts of a tour (`stage_depot_avg`…) |
| Agenda | `slots_offered`, `slots_booked`, `no_shows`, `cancellations`, `overbooked`, `lead_time_avg`, `lead_time_p90`, `booking_horizon` |
| An element with a property of its own | `property:NAME`, its value at the end of the run |

**Model KPIs.** The clock's *Model KPIs* (`kpis`, `name = expression` records) compute the model's own indicators from
the statistics above — `stat('Paint', 'state:BREAKDOWN')`, `stat('Line', 'output')`, `team('Ops', 'utilization')`,
`now()`, `observed()` (the time the statistics cover: without the warm-up) — and the KPIs before them by name. An OEE, for instance:
`availability = 1 - stat('Line', 'state:BREAKDOWN')`, `performance = stat('Line', 'output') * 1.0 / (observed() * availability)`
(an ideal cycle of 1), `quality = 1 - stat('Repaint', 'input') / max(1, stat('Line', 'output'))`,
`oee = availability * performance * quality`. `param('Line', 'takt.constantValue')` reads an element's parameter as the run was built (a configuration key, as
`simulean_params` lists it), so a KPI never hard-codes a value a study may vary: `performance = stat('Line',
'index_count') * param('Line', 'takt.constantValue') / (observed() * availability)` stays right when a study changes the
takt. They are reported as `model.kpi:name` whenever results are captured — the live dashboard, the end of a run,
every replication of a study — and read like any statistic.

**Per-item records (tallies).** An element's `tallies` (`name = expression`, evaluated as each item **enters** it —
e.g. `tis = age` at the sink, `late = age > 48`) give `tally:name:mean|std|min|max|p50|p90|p95|count`; with `tallySplit`
(a label) also per value, `tally:name[value]:…` — in a study, `Exit.tally:tis[*]:mean` gives one metric per value.

**In a study** a metric is a path: `model.makespan`, `Element.statistic`, `team:Team.statistic`, `list:List.statistic`,
`reaction:Name.statistic`, `Element.tally:name:p90`, a named port's statistic `Owner.Port.statistic` — `Line.Seats.input`
(the parts that entered a paced line's *Seats* station), `Line.Seats.callOff.output` (its call-off orders): the port
as the results name it, the same in a KPI display record and in `stat('Line.Seats', 'input')` (see [docs/agents/workflow.md](../agents/workflow.md)); its result
is `{mean, halfWidth, n}` over the replications, the half-width of the confidence interval (95 % by default). `derived`
metrics compute values from them per replication. A metric has the name you give it (*Pick 1*, *Mean wait*), which the tables, the charts and the files keep; a formula, such as a `derived` metric or the fitness of a search, reads
it with _ for anything that is not a letter or a digit: `Pick_1`, `Mean_wait`.

## Reading them in the Results tab

Choose the scenario and, with several, the one to compare it *against*: the figures at the top, the table and the charts follow. *View* decides what is shown first;
*Auto* proposes one for the kind of model. In the table, click a heading to sort by it and draw it, click a name to see it over time, and right-click a figure to
keep it at the top. The bar at the end of each row is how it spent its time. A figure at the top says whether the difference is better or worse, and says so only when it is
larger than the two intervals together. That is a strict test: two scenarios run with the same seeds can be compared run by run, which sees smaller differences ([a fair comparison](recipes.md#running-and-measuring)). In a wide window the scenarios are a list at the side. *Over time* tells the values under the pointer. *Other measures* finds any other statistic by a word. *View ▸ Change it…* shows, hides and orders the blocks and chooses the columns; what you change is
remembered for the model, and *Save as* keeps it with the project for any other.

### Making a chart

Press *Keep* under any chart of the tab to have it among the saved ones, or *New chart…* and choose what you want to know: compare scenarios, compare elements, follow
something over time, see how time is spent… The chart appears with these results; say under it what to draw, of which elements and in which scenarios, always from
menus with what the results have. *More* holds the title, names by pattern (`Mill*`), the interval and the size of the exported picture. A question in grey says what the run did not record. A
saved chart is drawn again for each new result, and a `Dashboard` can show it in Play.

## Your data from Excel

**The arrivals of a Source.** Prepare a sheet with one row per arrival and these headings, written like this:

| Column | What it is |
|---|---|
| `Time` | When it comes, in the time unit of the model, from the start of the run |
| `Name` | The type of the item |
| `Q` | How many come together |
| any other (`due`, `customer`…) | A label that each item carries |

1. In the SimuLean window, *Build ▸ Library ▸ Tools ▸ Data ▸ Data Table* places a table in the scene.
2. In its Inspector set *Source* to *File*, choose the file and, in Excel, the sheet, and press *Load the file*. The model keeps a copy of the rows: load it again when the file changes, or turn on *Read file at run*.
3. In the Source set *Mode* to *Schedule* and *Data table* to that table.

Arrivals counted by the hour, and not one by one, go in a table with the columns `Start` and `Rate` and the mode *Rate Table* (`Rate` = arrivals per time unit of the model).

**Any other data** — times by product, a matrix of setups, a price — is a Data Table too, read by an expression: `table('times', item.type, 'minutes')` finds the row of that type and gives its column *minutes*
([Expressions.md](../../Assets/Docs/Expressions.md#functions)).

**Data for several models**: *Data ▸ Bring in a file* copies a CSV or Excel file to a table of the project's database; a Data Table with the *Source* SQL reads it.

⚠ A model in hours reads hours: 08:30 after a start at 06:00 is 2.5. The *Seconds per Time Unit* of the Simulation Clock says which unit it is.

## Where things are kept

| What | Where | Notes |
|---|---|---|
| The model | the Unity scene (`.unity`) | A run extracts it into a `SimulationConfig`; `UnityModelExtractor` exports it as JSON |
| Project settings | `ProjectSettings/SimuLeanSettings.json` | Shared through version control: database path, results folder, confidence, export formats, library packs |
| Input data (tables) | the project database `SimuLeanData/simulean.db` (SQLite) and the scene's data tables | Import a CSV / Excel file in the SimuLean window (*Data ▸ Bring in a file*) or with `simulean_query import=…`; a data table reads the database, a file or inline rows, and keeps a snapshot so every run reads the same data |
| The last result set | memory (the Results tab, `simulean_results`) | Every run, study and optimisation publishes its set; it is **not stored** unless you save it |
| Stored result sets | the project database (`rs_*` tables) | *Save* in the Results tab or `simulean_results action=save`; compare and chart them later. The unit of the times is kept with them; a set stored by version 1.5.1 or earlier says `unknown` |
| Exported results | the results folder (`SimuLeanResults/`, git-ignored) | Excel (readable sheets), CSV (one file per table), JSON, or SQLite tables, by `simulean_results action=export` or the export formats of the Experimenter / Optimizer |
| A report to send or print | the `.html` file you choose | *Export ▸ Report of this view* in the Results tab: the view shown, with its charts and tables, in one page |
| What happened when | the CSV files you name, inside the project (e.g. `Temp/runs/`) | `simulean_run_headless` / `simulean_run_start` / `simulean_optimize_start` (the best candidate's re-run) with `timeline=<csv>` (state intervals: `run, scenario, replication, scope, name, state, start, end`) and `file=<csv>` (item stays: `run, scenario, replication, item, element, start, end`); paths relative to the project; the answer gives the files and their row counts, never the rows |
| A run against a recorded history | `Temp/simulean_trace/<history>_comparison.csv` (per job) and the answer's `comparison` (per scenario) | `simulean_run_headless` / `simulean_run_start` with `compare=<csv>` (columns `item`, `station`, `start`, `end`, optional `crew`, `weight`): start / end errors, same station, crew overlap, order, progress |
| Pictures and videos | `Recordings/` (git-ignored) | `simulean_capture` → `Recordings/Captures`, charts → `Recordings/Charts`, recorder takes → MP4 |

A result set holds: the scenarios and their parameter values, every replication (seed, metrics, every element's,
resource's and list's statistics, optionally time series and the state timeline), the metadata (horizon, warm-up,
replications, seeds, algorithm…).

A model with traffic control also gets a **`segments`** table (the *Segments* sheet of the Excel export): one row per
track of the network a vehicle entered or waited for, with its two nodes (`from`, `to`), `capacity`, `traversals`,
`waits`, `wait_total` and `occupancy_avg` (the time-weighted mean of the vehicles on it) — where the congestion is.
The model's `traffic` statistics are their sums: `traffic.waits`, `traffic.wait_total`, `traffic.wait_max` (the longest a vehicle
waited for a track or a node, a wait under way included: a floor that has stopped shows here), `traffic.deadlocks_resolved`
and, when the network reserves its nodes, `traffic.idle_passes` and `traffic.uncertified_entries` (entries a team that
avoids deadlocks could not certify: while it is 0 no deadlock can form among such teams). They are metrics and KPI tiles like any statistic:
`traffic.deadlocks_resolved` in a study, or a KPI display record
`traffic.deadlocks_resolved: label="Forced deadlock resolutions" target=0 better=lower`.

## Reproducing a result

The same model, the same seed and the same settings give the same numbers (each element draws from its own stream,
keyed by its name). A run answer and a result set record the effective settings — time unit, horizon, warm-up, end
condition, seeds, confidence — so they are enough to repeat it **with the same version of SimuLean**: another one may draw its random numbers in another way, and its [notes](../../CHANGELOG.md) say when. Renaming an element changes its draws; moving it in the
Hierarchy may change the order of simultaneous events.
