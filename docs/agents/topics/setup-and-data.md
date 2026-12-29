# Topic: setups and data

Read after the core ([workflow.md](../workflow.md)) when a station changes over between products, when arrivals come
from a schedule, or when parameters come from data.

## Sequence-dependent setups

On the station (Multi-Server, Combiner…): `setup.when` = `None` (default), `LabelChange` (a setup when the label
`setup.label` differs from the previous item's) or the other options listed by `simulean_types`; `setup.time` (a
distribution, default `Constant~1` in a scene: the time of every setup no matrix row matches — set it, or give a `*,*`
row); `setup.setupFirst`; `setup.keepForProcess`. A setup crew:
`setup.setupBy.team` (resources: [resources.md](resources.md)).

A setup without a crew can hold a job until a date: `setup.when = EachItem` and `setup.time = Expression~max(0, <date of
the item> - now())` (e.g. `table('Orders', item.order, 'release')`). The station waits in SETUP without asking for its
process crew, which is requested when the setup ends. A study sets it with factors (`Station.setup.when`,
`Station.setup.time.strategyType = Expression`, `Station.setup.time.expression`). A stop of the station (a shift)
pauses a setup, so the wait then counts working time.

A turnover after each item (cleaning a room, resetting a fixture): `setup.when = EachItem` with `setup.after = true`
(Multi-Server, Combiner). The setup starts when the item leaves its server / assembly, which shows SETUP and takes no item
until it ends — also after the last item, so an AfterCurrent stop (a session's end) waits for it. Its time may read the
item that left (`Expression~max(0, item.tv - min(item.ind, 15))`). `setup.readyAhead = 15`: an upstream station with
`reserveExit = true` may reserve the place once no more than 15 of the turnover are left, so its job (a preparation)
overlaps the end of the turnover; the item waits in its slot until the turnover ends. An item without a reservation
waits for the end. Refused by the build (`simulean_validate` errors): `after` with `LabelChange`, a matrix,
`keepForProcess` or another station type; `readyAhead` without `after`. A turnover crew (`setup.setupBy`) comes while
the station is stopped too.

A setup matrix is a data table `from` / `to` / `time`, loaded with `simulean_load_table object=Station file=matrix.csv`:

```csv
from,to,time
,*,10
A,B,5
B,A,Triangular~4~6~9
*,*,8
```

**Where the file goes and what it is called:** put the data file in the model's folder
(`Assets/SimuLeanModels/<Model>/matrix.csv`) and pass that path (`file` is absolute, or relative to the project or to
`Assets/`; a bare name is not looked up in the model's folder). The file is read into the scene (not copied); with
`readAtRun = true` every run reads it again, else a changed file warns. The command creates a Data Table named
`<Station> setup matrix` (for a Source: the object `<Source> table`, whose table name is the Source's name) and links it; a table already linked is
reused under its name (`data:<name>.file` in a study).

`*` is any value; an empty `from` is the first setup (no previous item); a `time` cell is a number or a distribution
text; the column names `from`, `to`, `time` are lower-case and case-sensitive. Lookup, most specific first: (from,
to), (from, *), (*, to), (*, *); no row = `setup.time`. The answer's `read`
shows each row as it was taken — `(first setup) → any: 10`, `A → B: 5`, `any → any: 8` (the first 12) — with the
`lookup` rule: check it before running.

- Group the waiting items by the station's setup: the Queue's `groupBySetup = true`, `groupLimit` = how many items in
  a row may leave ahead of the oldest waiting one (the count restarts each time the oldest leaves); **0 (the default) =
  no limit** (the oldest may wait long: `stay_max`). Only items the station is set up for (its slot's last
  `setup.label` value) overtake; before its first setup the queue releases FIFO; it scans its own items (`offerScan`,
  0 = all).
- Statistics: `Station.setups`, `Station.setup_time`, `Station.setup_time_avg`; `utilization` does not include setup
  time (the state `SETUP` has its own share: `Station.state:SETUP`). `setups` counts every setup done, the first of
  each slot included (`setupFirst`, on by default — even when its matrix time is 0); `setupFirst = false` leaves it
  out.
- Study factors: `Station.setup.when=None|LabelChange`, `Station.setup.time.constantValue=…`; another matrix file:
  `data:Station setup matrix.file`.

## Arrivals from a schedule

`simulean_load_table object=Src file=arrivals.csv` puts a Source on a schedule (`mode = Schedule`): columns `Time`,
`Name`, `Q` (quantity) and any label columns (they override `createLabels` of the same name). The names `Time`, `Name`
and `Q` are case-sensitive (`time` is a label column: the answer's `notes` say so); `read` sums up how the rows are
taken (arrivals, the first and last time, the labels). A study varies the file with `Src.table` or a query with
`Src.tableSource`.

**On lorries**: with `carrierColumn = lorry` (a label column of the table) the items of consecutive rows with the same time and the same value come inside one item, called `lorry`; a row without a value brings its items loose.
A Separator (`mode = Unpack`) takes them out and lets the empty one go by its `emptiesDestination`; give it `transportBy` and each load waits for the forklift or the crane that lifts it, and the lorry with them.
`carrierPrefab` is the look of the lorry, `carrierFloor` its deck (`2.44, 13.4`).

## A storage's stock at time 0

`simulean_load_table object=Storage file=stock.csv` gives a Storage System (a rack, a yard block, a ship's bays) its
initial contents: a Data Table `<Storage> contents` read into `contentsFrom`, one row per load — `lane` (the lane id),
`position` (optional: 1 = stored first, the bottom tier or the far end of a deep lane; without it, the row order),
`type` (optional: the item type, else `Item`), `labels` (optional: label records `name=value; name=value`, for labels each
load has its own of — a tote's stock of its one SKU among hundreds) and any label columns. Other column names:
`contentsLaneColumn`, `contentsPositionColumn`, `contentsTypeColumn`, `contentsLabelsColumn`. The table is checked against the lanes when it is loaded and at every
build: an unknown lane, a position past the lane's places or taken twice, more loads than places, two types in a
single-SKU lane or a load larger than its position is refused, naming the rows. The loads enter through a link at the
start of each run: `input` and `content` count them from time 0, `putaways` does not. Only the loads present at time 0
go in the table (a manifest's loading rows belong elsewhere: an SQL data table can select them). A study varies the
stock with files as levels, `<Storage>.contentsFrom=A.csv|B.csv` (each file becomes that run's table; a level naming
a data table of the model selects it), or the table's own file with `data:<Storage> contents.file`.

## A database and fitting

- `simulean_query import=file.csv` loads a file into the project database; `simulean_query sql=…` reads it. Any column name is kept (a
  SimuLean export too): one with spaces or signs goes between double quotes in SQL (`"CI 95% low"`).
- `simulean_fit values=… into=Srv.delayStrategy` ranks distributions for the data and writes the best into the field.

## Data tables read by expressions

A Data Table (add it with `simulean_add_element type="Data Table" name=Jobs`, then `simulean_load_table object=Jobs file=jobs.csv`: any
columns; the answer gives them) is read by expressions (`Assets/Docs/Expressions.md`: the table
functions) and varied as `data:Name.file`.
