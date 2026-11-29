# Topic: reconstructing a recorded history, and forecasting from now

Read after the core ([workflow.md](../workflow.md)) when the task is not "what would this system do" but **"what did
it do, and when will it finish"**: a log of what happened (jobs started and ended, where, by whom, materials arrived)
is to be replayed through the model to get the metrics the log does not have (utilisation, waits, blocking, the
progress curve), and the remaining work is to be forecast from the current state. This is a mode of its own: the model
keeps its logic, and a study forces it, step by step, to follow the history.

Two scenes of the same model are usual: **backward** (from the start to now, `maxTime` = now) and **forward** (from
now to the end, starting from the current state). Both are driven by data tables and study factors; the scene is not
edited for each history.

## The data to prepare (one row per job)

From the log, per job (an operation of one discipline on one object, keyed by an id the item carries as a label):

| Column | Meaning |
|---|---|
| `start`, `end` | when it really started and ended (empty if it has not) |
| `state` | done / running / pending at now |
| `station` | where it was done (the station's name, as in the scene) |
| `crew` | who did it: member names separated by `;` (as the team's members are named) |
| `earliest` | the time it may start: its real start, or **now** for a job that had not started (it does not start in the history) |
| `anchor` | the end the backward run must keep: the real end for a done job, a time after now for a running one, −1 otherwise |
| `duration` | the working time it took (with the calendar clock: the hours inside the working windows, not the elapsed time) |

Also: the arrivals as they happened (materials, orders), and the order tables (the sources' rows) **sorted by the
real entry of each order into its first station**. A Schedule source releases its rows in table order: a row whose time
is earlier than the row before it arrives with that one, so give each row its real entry (or keep the planned arrival
and let the hold of step 2 wait).

**One item, several jobs.** An order that passes three stations is three jobs, but an item carries one key and an
expression cannot join texts (`item.order + '-cut'` fails). Give the table one row per item with a set of columns per
operation (a cut start, a weld anchor, a weld crew…) and let each station read its own columns
(`table('Jobs', item.order, 'weld_anchor')`). `table()` looks the key up in the first column (a fourth argument names
another).

**The table itself.** A data table of its own is added with `simulean_apply` (`{"op": "add", "type": "Data Table",
"name": "Jobs"}`, then `tableName = Jobs`, `source = File`, `fileName = <file>`); `simulean_load_table` fills a Source's
or a station's own table instead. A study then gives the file as a data factor (`data:Jobs.file=<file>`), so one scene
serves every history. The working-time columns (durations, and with a calendar the anchors below) are computed from the
log by you: no command derives them.

**The clock.** A model in working hours (e.g. 16 h a day) cannot place overtime, a Saturday or a holiday: those hours
collapse. For a real calendar run the model in calendar hours (the clock's `startDateTime` a real date: the shifts and
`extraWindows` read it) and give the off-shift time as stops: a shift with the weekly pattern, the holidays and the
observed one-off windows as `extraWindows` (a Saturday, overtime), or a timetable of the observed off-shift intervals
(see [resources.md](resources.md), downtimes and shifts). Durations are then working hours.

- The shift's `mode = Immediate`, so the job in hand pauses at night (the default `AfterCurrent` runs it to its end);
  with a crew, `processBy.preemption = Resume` on the station and the same shift on the team (`teamTargets`).
- Overtime worked by a crew is overtime of its stations too: give both the window (one shift for the welders and the
  weld stations, another for the rest).
- Anchors and holds are then written in working time with `worktime(a, b)` (the element's working time between two
  instants, from its shifts): a job ends at its real end and is released at its real start although the nights pause it
  (the recipe below). Without stops the replay is exact too, but the stations look busy all night: their utilisation is
  wrong.

## The recipe: force one more thing at each step

Each step is a set of study factors over the scene (no scene edit). Measure after each step (below) and stop at the
step the task needs.

1. **Anchor the end.** Each station's process time reads the job table: `delayStrategy.strategyType = Expression`,
   `delayStrategy.expression = table('Jobs', item.job, 'anchor') >= 0 ? max(0, worktime(now(), table('Jobs', item.job, 'anchor'))) : table('Jobs', item.job, 'duration')`.
   Every done job ends when it really ended, whatever the model's sequence was. For a job running at now, the anchor is
   now plus its planned remaining working time. Without a shift `worktime(now(), t)` is `t - now()`.
2. **No start before the real start.** A setup without a crew holds each job until its `earliest` time, and the crew is
   asked when it ends: `setup.when = EachItem`, `setup.time.strategyType = Expression`,
   `setup.time.expression = max(0, worktime(now(), table('Jobs', item.job, 'earliest')))`. Held jobs, waiting
   materials and jobs that had not started stop starting early. The held job occupies its station meanwhile (in
   `SETUP`).
3. **The real station.** On each element that chooses among parallel stations (a queue or source in front of them):
   `outputStrategy.strategyType = BestScore`, `outputStrategy.whenBestFull = Wait`,
   `outputStrategy.scoreExpression = if(table('Jobs', item.job, 'station') == '', out.free, out.name == table('Jobs', item.job, 'station'))`.
   So a waiting piece does not hold back the ones behind it: a queue offers any accepted item (`offerOrder = AnyAccepted`),
   the sources read their tables in the real order of entry, and items that arrive together are listed by their real
   start. Stations that follow in a fixed line keep their lane.
4. **The real crew.** `processBy.crew = table('Jobs', item.job, 'crew')` on each station: the job takes exactly the
   named members, also when they were fewer than the usual crew ([resources.md](resources.md), a station's request).
   With the request order by real start as well:
   `processBy.priority = table('Jobs', item.job, 'start') >= 0 ? 10000 - table('Jobs', item.job, 'start') : 0` (a job
   not started yet last: with `preemption = Resume` a higher priority would take the crew from a running job) and the
   team's `requestOrder = |priority desc`. A job paused at night resumes with whoever is free (`jobOnMemberStop =
   HandOver`); `WaitForSame` on the team keeps its crew.

A study with all four (JSON, so the texts keep their commas and quotes):

```json
{"data:Jobs.file": "Data/history_jobs.csv",
 "Cut 1.setup.when": "EachItem",
 "Cut 1.setup.time.strategyType": "Expression",
 "Cut 1.setup.time.expression": "max(0, worktime(now(), table('Jobs', item.job, 'earliest')))",
 "Cut 1.processBy.crew": "table('Jobs', item.job, 'crew')",
 "Plate yard.outputStrategy.strategyType": "BestScore",
 "Plate yard.outputStrategy.whenBestFull": "Wait",
 "Plate yard.outputStrategy.scoreExpression": "if(table('Jobs', item.job, 'station') == '', out.free, out.name == table('Jobs', item.job, 'station'))",
 "Plate yard.offerOrder": "AnyAccepted"}
```

(one entry per station and per choosing element; `simulean_validate factors=…` checks them all before a run).

## Measuring the reconstruction

Give the run the history: `simulean_run_headless factors=… compare=Data/history.csv` (also `simulean_run_start`).
The history is a CSV or Excel file with one row per job: `item` (the item's name in the job trace, or that name without
its number when the items have names of their own), `station` (an element, or the common name of parallel ones:
`Lathe` = `Lathe 1`, `Lathe 2`), `start`, `end` (empty = not yet), and optional `crew` (member names, `;`) and `weight`
(e.g. planned hours, for the progress). Each scenario's answer gets `comparison`, up to the run's end (its first
replication), model − real:

- `start_error_avg` / `_p90` / `_max` / `start_bias`, the same for `end_*`, `finished` / `finished_model` (jobs ended);
- `same_station` (share at the element recorded), `crew_overlap` (shared members / all members), `order` (Kendall's
  tau of the starts per station: 1 = same sequence), `progress` / `progress_model` (weight ended / total weight).

The per-job table goes to `Temp/simulean_trace/<history>_comparison.csv` (`files.comparison`). A job's run start and
end are its station's PROCESSING stretch while the item is there (exact at a station of capacity 1), its crew the
members who did process work for the item there. A job recorded at `Weld 1` and done at `Weld 2` is matched and counts
against `same_station`; a history that names the group (`Weld`) accepts any of them. **Read `matched` and `untimed`
before the errors**: the errors cover only the jobs with run times. A job went through in no time when its anchor or
hold was already past as it arrived — `untimed` (at the station, no processing) or not matched at all (a stay of no
length is not recorded) — so a low `matched` or an `untimed` above 0 means a stretched replay, not a good one: a
different sequence (anchored ends alone), or the shifts' mode and `worktime`. The per-job file is named after the
history and overwritten by the next run with it: copy it to keep it.

**Utilisation over the working time.** `utilization` is over the whole run, nights included; over the time on shift it is
the element's `utilization_onshift`, and for a team a `derived` metric `u / (1 - off)` from `team:T.utilization` and
`team:T.state:OFF_SHIFT`.

With all four steps and anchored ends a history is replayed to minutes; what is left is usually the transports, whose
times the backward scene takes as means per origin rather than move by move. A job that still does not start in time
points at the step that is missing: it waited for its crew (force the crew), for a piece held elsewhere (force the
station) or started too early (hold it until its earliest start).

**What a forced run is for.** With everything forced the backward run is a replay: it gives the history's metrics, it
no longer tests the model's logic. To learn whether the model's own rules explain the history, run the unforced
variants too (real durations, nothing forced) and compare; the gap is the part of the history the model's logic does not
reproduce. To tell which deviation explains most of it, force one at a time — a job table per variant, where the jobs
not forced keep neutral values (earliest 0, no crew, the planned duration), given as `data:Jobs.file` — and compare each
with the unforced run. Anchored ends alone are not such a variant: once the sequence differs, later anchors are already
past and those jobs take no time (`untimed`). Holding jobs (the second step) needs the sources in the real order of entry: a held
job waits in its station (in `SETUP`) and blocks the queue behind it.

## Forecasting from now (the forward scene)

The simplest forward run is the forced backward run continued past now: a longer horizon, the jobs not started held to
`earliest = now` with their planned durations, a job running at now anchored at now plus its planned remaining working
time, and the calendar ahead in the shifts (no overtime that is not decided). The replay part keeps matching the
history (`compare=` still applies) and every job pending gets its end. Read dates with the clock's `startDateTime`.
A separate forward scene starts from the current state instead (the pieces where they are, the jobs running with their
remaining time, materials still to come at their planned times; see the arrivals in
[setup-and-data.md](setup-and-data.md)). The
durations of the jobs still to do come from the plan, or from the plan times the performance observed so far
(observed working time / planned, per discipline). With a real calendar, give the forward run the planned working
windows ahead (the known holidays and closures; overtime that nobody has decided yet cannot be known). Validate a
forecast against what happens later: the end of the work and each job's end.

## Limits today

- A job's run start and end are read from its station's state: exact at a station of capacity 1; at a station that
  holds several items at once, the stretch is the station's, and its crew is not told apart.
- The backward scene's transports take times per origin (means), not each recorded move.
- The job table is prepared by hand from the log (working-time durations and anchors): no command derives it.
