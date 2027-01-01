# Topic: decisions — routing, admission, release order, reactions, rules

Read after the core ([workflow.md](../workflow.md)) when the model decides something: where an item goes, which item
goes next, what an element admits, which request a team serves, what happens when something changes. Read the model's
decisions with `simulean_model section=logic` (one sentence each, its raw `settings`, what it `reads` / `writes`; in Play
its `live` counters) before changing them.

## Routing (where an item goes)

`outputStrategy.strategyType` = `FirstAvailable` (default; in connection order, so an exit after a sink is never used), `ShortestQueue`, `RoundRobin`, `MostAvailableCapacity`,
`PriorityBased`, `Parameterized` (only from code: `outputStrategy.parameterKey` names a parameter of `SimContext.ModelParameters`; without it, the first available. For an output whose number a label holds use `Expression` with `item.x`; for a label that names the element to go to, `TowardDestination`), `Expression`
(`outputStrategy.routingExpression`: the output number, from 0, in connection order; a text that is not a number is refused), `Probability` (`outputStrategy.weights`: one weight per output in connection order, comma-separated, normalised — `0.9,0.1`), `BestScore`, `Rule`, `TowardDestination`.

- **To the element each item names:** `TowardDestination`: the item label `outputStrategy.destinationLabel` (default `dest`)
  holds the element's name, and the item takes the output on the shortest route there. With several junctions on the way, set
  it on each. `requireRoom = true` with `fallbackOutput` (a recirculation) for a loop; else the item waits for its best output.
- **The best destination by a rule:** `BestScore` with `outputStrategy.scoreExpression` over `out.x` (the candidate:
  `out.content`, `out.name`, `get(out.name, 'orders')`) and `item.x`; highest wins, ties to the first;
  `outputStrategy.whenBestFull = Wait` waits for the best (else `Skip`). Never nested ternaries over the outputs.
- **`Skip` vs `Wait` and admission:** `Skip` scores only the outputs that can take the item now (room, admission, not
  stopped); `Wait` scores every output whose admission accepts the item and waits for the best. An output whose admission
  refuses the item is never chosen in either mode — keep an item from an output with that output's admission.
- **`Probability` draws once per item and keeps the draw:** when the drawn output is full the item waits for it (the
  sender shows `BLOCKED`); `whenBestFull` does not apply to it (only to `BestScore` and `Rule`). The shares hold only
  if every output has room for its share: give them capacity, or route by `BestScore` / `FirstAvailable` when an item
  must go elsewhere rather than wait. Without weights nothing leaves: the build warns (`… Probability routing has no weight above 0 …`).
- The order of the outputs is the Next Elements' order (`simulean_reorder`).
- Live counters: items per output and the last choice with its scores and the item's labels (the first four), e.g.
  `last → Cell B (10) for item 120 (P) {family=2, prio=3}` (data: `last`, `lastScores`, `lastItem` {id, name, labels}).
  The size labels of the item's 3D model (`width`, `height`, `length`, `loadFloor`) are not among them: the data gives
  them apart, as `size` (here and in `simulean_diagnose`).

## Expressions: conditions, choices, weights

- **Conditional:** `cond ? a : b` (nests: `a ? b : c ? d : e`) or `if(cond, a, b)`; only the chosen branch is evaluated.
- **`pick(w1, v1, w2, v2, …)`**: a random value with probability proportional to its weight — **weights are normalised**
  (`pick(7, 'std', 3, 'rush')` = `pick(0.7, 'std', 0.3, 'rush')`); a negative weight stops the run, all zero gives no value.

## Admission (what an element takes)

`inputStrategy.strategyType` = `Default`, `SingleLabel` (`inputStrategy.singleLabelName`, `singleLabelValue`),
`MultiLabel`, `Condition` (`inputStrategy.condition`, an expression: `element.open == 1`, `content('Buffer') < 3`).
**Merge priority** (any rule): `inputStrategy.priority` = the feeding elements served first (names, highest first), the
others in turn after them; `inputStrategy.priorityLimit` = items in a row from the inputs ahead before one that waits
takes the next place (1 = alternate, 0 = strict). A name that does not feed the element fails the build.
Live counters: `entered` (items that entered — one each), `refused` of `checks` (evaluations of the condition: each offer
and each check by a sender counts, so an item may be checked several times) and `wakeUps`, e.g.
`entered 20 · refused 180 of 226 checks · woken 6`.
**An admission never sees the labels of its own hand-over** (the sender's `exitLabels`, its own `entryLabels`): they are
applied after routing and admission have decided. To admit or route by a label, set it one step earlier (the sender's
`entryLabels`, the source's `createLabels`).

## Release order (which waiting item goes next)

A Queue: `offerOrder` = `FIFO` (default) or `AnyAccepted` (any item a receiver takes), `offerSort` (an order:
`priority desc`, `item.prio * 10 + age desc`, `due`; **several keys** comma-separated, `prio desc, age desc`: the first
decides, the next breaks its ties, then arrival order; a key that is not a number ranks as 0), `offerScan` (how many it looks at), `offerRule` (a C# rule),
`gated` (released by reactions), `groupBySetup` / `groupLimit` (by the receiver's setup). The live counters: `left`
(every item that left), `released` (those that waited and the order chose) and `passedThrough` (left at once on arrival,
no decision); `lastReleased` with the item's labels (`lastReleasedItem` in the data). A choice rule adds
`ruleCalls`, `ruleErrors` and `last score` with the item it scored (`lastScoreItem`) when the line does not already name it.

**A head item no output can take blocks the queue under `FIFO`:** only the head (the best by `offerSort`, if set) is
offered, and when the routing finds no output for it (`whenBestFull = Skip` with every output full or refusing it, any
routing whose outputs all refuse it) it keeps its place and the items behind wait, even one that another output would take
(the Queue shows `BLOCKED`). To let the next items pass, use `offerOrder = AnyAccepted` (each held item is offered,
oldest / best first, bounded by `offerScan`).

List pulls take expressions in their query and order (`prio * 2 > 3 | max(prio, 1) desc`); a list's own order is
`defaultOrderBy`. A team's request order: [resources.md](resources.md).

## Restoring a planned sequence (resequencing bank)

A **Resequencing Bank** (`UnityResequencingBuffer`) holds items in parallel lanes and releases them in the planned
order: `lanes`, `laneCapacity`, `sequenceLabel` (the numeric item label of the plan: 1, 2, 3…), `firstSequence`,
`laneRule` — `SequenceFit` (keeps the order per lane), `SameGroupTail` (joins the lane ending in its group, with
`groupLabel`, e.g. a colour: keeps colour blocks together) or `Shortest` (a plain bank) — and `maxWait` (how long the
oldest lane front waits for the expected number before giving up on it; 0 = until the bank is full). For **colour
sorting** before a paint booth set `releaseRule = GroupRuns` (default `Sequence`) with `laneRule = SameGroupTail` and
`groupLabel`: the bank releases whenever the output takes an item — the last colour again while its block is shorter
than `maxRun` (0 = no limit), else the colour with the longest run at the lane fronts; a front past `maxWait` leaves
first. When the booth is faster than the arrivals the bank stays nearly empty and colours barely group: set `minStock`
(a new run starts only once the bank holds that many items; the run of the last colour goes on below it; keep a
`maxWait`) and `spreadEmptyLanes` (an item needing an empty lane takes the one empty the longest, not the first). Pick
`minStock` with a small study: fewer colour changes against WIP and lead time. `group_run_avg` measures the blocks. Its
results: `released_in_sequence`, `out_of_sequence`, `sequence_adherence`, `group_runs`, `group_run_avg` and per lane
`lane_entries:0`, `lane_entries:1`… Its view can stand on a
store's compartments (`slotsRoot`, [present.md](present.md)).

## Conveyors and length-limited lanes (entry spacing)

A **Length-Limited Lane** (`UnityLengthLimitedQueue`: a roller conveyor, an accumulation lane) holds items by length:
`laneLengths`, `gap`, `defaultItemLength` / `lengthLabel`, `speed` (0 = no transit time). With a `speed` a lane takes
the next item only once the last one has moved its own length + `gap` away from the entry (`(length + gap) ÷ speed`;
a stop of the lane pauses it): an item offered sooner waits upstream, and its sender is blocked meanwhile. So a lane
accepts at most one item every `(length + gap) ÷ speed` — 0.65 m totes, 0.2 m gap at 0.5 m/s: one every 1.7 s; when
the sender's `BLOCKED` share grows, the conveyor is the bottleneck (raise `speed` or split the flow).
**Carriers** (a sorter's trays, a chain conveyor): `entryPitch` (m between carriers, 0 = off) and `entryPhase` (a time a
carrier is at the entry) — an item enters only as a free carrier passes, one per carrier (the lane holds
⌈length ÷ pitch⌉), at most one item every `entryPitch ÷ speed`. Lanes of one chain: each `entryPhase` = the first one's +
the travel between their entries, so items keep their carriers.
**A photo-eye:** `simulean_invoke object=<lane> action=AddPhotoEye` adds a child object `Eye 1` (the next, `Eye 2`…) halfway along the first lane;
set on it (`object=<lane>/Eye 1` when several lanes have one) `distance` (m from the lane's entry), `lane`, `sensorName` (empty = the object's name) and `jamTime` (blocked this long = jammed; 0 = never). A reaction
with the lane in `sources` hears `EyeBlocked`, `EyeCleared` and `EyeJammed` (`sensor` = one eye); in an expression
`eye('Lane', 'Eye 1')` is 1 while it is blocked, else 0.

## Reactions (something changes when a signal comes)

`simulean_add_element type=Reaction name=Open`, then:

| Key | Values |
|---|---|
| `sources` | the elements it listens to (names) |
| `message` | with `signal` = `Message`: the message it listens to (sources / team = whom for; none = every message of that name); `signal.value` is what it carries |
| `signal` | `ItemEntered`, `ItemExited`, `StateChanged` (`state` filter), `Stopped`, `Resumed`, `ProcessEnded`, `RunStarted`, `Every` (`period`, `firstTime`: -1, the default, = one period after the start; 0 = at the start too), `AtTime` (`atTime`), `AtTimes` (`atTimes`: a list of times, it fires at each in time order — the cut-offs), `WaitTimedOut`; for visual actions above all: `ProcessStarted` (`signal.stay` = the work's duration), `ItemReady` (a Delay's item reached its time; of any other element it is refused), `ItemBlocked` (an item ready but refused, once per item), `Indexed` (a Paced Line, once per vehicle: `signal.pitch`, `signal.stay` = the takt). Of a team's members (`sourceTeam` = the team, beside or instead of `sources`): `Loading` / `Unloading` (a load / unload starts: the item, `signal.stay` = its time), `StateChanged`, `Stopped`, `Resumed`; their visual actions move the member's own parts. An entry into a Delay, a Multi-Server, a single-job station or a Paced Line carries `signal.stay` too. Of a continuous element: `LevelReached`, `Full`, `Empty`, `RateChanged` (on starting, stopping, reaching or leaving its max rate; [continuous.md](continuous.md)) |
| `condition` | an expression; the actions run only when it holds |
| `timing` | `NextEvent` (default) or `Immediate` |
| `reactionEnabled` | on / off (a study factor: `reaction:Open.reactionEnabled=true\|false`) |
| `actions[i].kind` | `SetItemLabel`, `SetElementProperty`, `Stop`, `Resume`, `PushToList`, `Release` (a Queue released on command: `value` = how many, empty = 1; a Stacker: `value` = the position whose stack leaves even partial, empty = every open stack; `timing` `NextEvent` only), `Retry`, `SetItemLook`, `SetItemModel`; coordination: `SendMessage` (`message`, `target` / `team`, `value`), `WaitForSignal` (`waitSignal`, `target` / `team` or `message`, `until` over `item` / `waited` / `signal`, `duration` = timeout), `Hold` (`state`, default `HELD`), `ReleaseHold`; flow ([continuous.md](continuous.md)): `SetRate`, `SetFractions`, `Bypass`; visual (view only): `MoveItem`, `TurnItem`, `AnimatePart`, `AttachItem`, `DetachItem`, `ShowPart`, `HidePart`, `Effect` |
| `actions[i].…` | `target` (an element; `onTeam` + `team` + `count` for members), `name` (the label or property written — the inspector's *Property*), `value` (an expression), `list`, `state`, `mode`, `duration`, `group`, `onlyIf` (a condition per action), `color` (`#RRGGBB`, `#RRGGBBAA` or a name: `red`) / `scale` (a factor; `SetItemLook`); `model` (a library model, as `simulean_place_model` names it) / `modelMode` (`Replace`, `AddInside`) / `keepScale` (Replace) / `scale` (AddInside; 0 = fitted) (`SetItemModel`); `SetItemLabel` writes on the signal's item (the one that entered, left, ended its process or timed out) |

- **A reaction opens a gate:** an admission `Condition` over a property, and *SetElementProperty* of that property — the
  write offers the refused items again at once (`wakeUps` in the logic report). A condition reading what an element or
  a list holds (`element.content`, `content('X')`, `origin.content`, `stat('X', 'output')`, `count('L', …)`,
  `list('L', 'content')`) is checked again whenever an item enters or leaves that element or the list is pushed or
  pulled (the logic report's *woken by*). Anything else is checked again only when the receiver frees a place or ends a
  stop; when it changes with no event — `now()`, a table, a team's state, a time-weighted statistic — add a `Retry`
  action of the receiver on a signal (`actions[0].kind = Retry`, `actions[0].target = <receiver>`). Never Stop + Resume pokes, never `maxWait`
  as a gate.
- **The gate's start state is the property's initial value:** set it explicitly (`simulean_set object=Pack
  key=properties.open value=1` for a gate open at the start; 0 for closed). A toggle every period: a reaction with
  `signal = Every`, `actions[0].kind = SetElementProperty`, `actions[0].target = Pack`, `actions[0].name = open`,
  `actions[0].value = 1 - get('Pack','open')`.
- **`Every` and the horizon:** an `Every` reaction fires at `firstTime`, then each `period`, **up to and including the
  horizon** — every event at the horizon time runs, as arrivals and process ends do. Period 1800 with horizon 28800:
  `fired` = 16 (1800 … 28800); with `firstTime = 0`, 17. The last fire acts at the very end, so a toggle at the horizon
  changes no statistic; count it or not in a KPI as the question asks.
- **Repeat a test:** a counter label and routing back to the input Queue with room for every return, or a zero-time
  Delay that sends it back. Never connect a full station to itself (a deadlock).
- **`SetItemLook` changes only what it sets:** `scale` alone keeps the item's colour, `color` alone keeps its scale.
- **A look variant** (`SetItemLook` with `value`): a text expression naming a material of the item's model — `'Primer'`,
  or `item.colour` to pick it by a label. List the materials in the scene's **Item Materials** tool
  (`simulean_set object="Item Materials" key=materials value=Assets/…/CarBody_Primer.mat,…`): for a model whose material
  is `CarBody`, the variant `Primer` shows `CarBody_Primer`; an unknown name shows the model's own.
- **A model inside an item, or another model** (`SetItemModel`): on `ItemEntered` at the take-away conveyor, add a
  carton inside the order tote — a reaction with `sources = TakeAway`, `signal = ItemEntered`,
  `actions[0].kind = SetItemModel`, `actions[0].model = WarehouseLoadUnits/CardboardCarton_400x300x250`,
  `actions[0].modelMode = AddInside` (the tote is the signal's item). AddInside centres the model on the item, rests it
  on its inner floor (or on the pieces already inside) and fits it inside with a margin — `scale` sets a factor instead;
  each firing adds one more piece. `modelMode = Replace` swaps the item's model (`keepScale = true` keeps its size). The
  model stays with the item: a visual it gets later (a station's output look) shows it too.
- **A look chosen by a label follows the label:** a reaction's `SetItemLabel` of the label a *Look By Label* reads
  changes the look at once.
- **Looks only** (`SetItemLook` / `SetItemModel` with `onlyIf`): a reaction whose every action is one of them is **view
  only** — inferred, there is no field to set; `simulean_model section=logic` marks it `viewOnly` and results are unchanged.
- **Visual actions** (view only: the picture, never the logic): `MoveItem` (`place`: a node of the element's model, `Exit`,
  `MySlot`, `Next.Take`, or an expression — `item.bay`, `item.lane == 1 ? 'Slot_1' : 'Slot_2'`; `via`: `Path_*` or
  `A|B`, empty = straight; `motion` `Square`: across the element's flow onto the place's line, then along it — a ride-in
  from a bank lane beside the booth's axis — no via), `TurnItem` (`motion` `Flow`, `ToPlace` + `place`, or `Rotate` + `amount` degrees),
  `AnimatePart` (`part`, `motion` `Rotate` (degrees) / `Translate` (metres) + `amount` + `axis`, or `ToPlace` + `place`, or `Translate` +
  `place` + `axis` and no `amount` — along its axis only until the item it carries, else its pivot, is level with the
  place: a crane's travel / lift / forks to `MySlot`, the item's slot —; `place=Rest` = its rest pose; `returnAfter`),
  `AttachItem` / `DetachItem` / `ShowPart` / `HidePart` (`part`; instant), `Effect` (`effect`, `part`). Each timed one has
  `durationMode` — `Seconds` (`duration` in model time), `Fraction` (of `signal.stay`, (0, 1]; only on `ItemEntered` of an
  element that knows the stay, `ProcessStarted`, `Indexed`), `Speed` (m/s, deg/s), `Rest` — plus `ease` and
  `withPrevious` (alongside the action before). Change one with `simulean_set object=<reaction>
  key=actions[2].duration value=0.25`. **A reaction is either view only or a model reaction** — the build refuses a mix
  (split it in two on the same signal); a view-only reaction schedules no event of its own (it runs after a model
  reaction built before it on the same signal, so it reads that one's labels), and its visual actions are absent
  headless (`fired` 0), so the model's results and event counts are identical. Their fields are never study factors. They act on the
  model of the element listened to — a part under another element needs a reaction of its own that listens to that one (`target` is not
  used). A part or place that model lacks is told by `simulean_validate` and when the run starts, listing its node names. How a look is built from
  them, and checked: `topics/present.md`, *A look from visual reactions*.
- Statistics `reaction:Open.fired`.

## C# choice rules

A rule (C# in `Assets/SimuLean.UserLogic`) scores the candidates of one site: routing (`IRoutingRule`;
`outputStrategy.strategyType = Rule`, `outputStrategy.rule`), release (`IReleaseRule`; a Queue's `offerRule`), dispatch
(`IDispatchRule`; a team's `requestOrderName = rule:X`), assignment (`IAssignmentRule`, each request × free member pair of
a team's batch; `assignment = Batch`, `assignmentRule = X`). `simulean_rule_new kind=routing name=… why=…` writes it from a
template (refused without a `why` naming the declarative form tried), write its `Score` in the file, compile it
with Unity's `recompile` (then `recompile_status` until it is `completed`; its `errors` are the compiler's, and a call that
fails meanwhile is only the editor reloading), then `simulean_rule_check name=… object=…`; `simulean_rule_show` lists who uses
it, and with no name the project's rules. Shipped examples:
`ShortestQueueRule` (routing, `FreeWeight`), `EarliestDueDateRule` (release, `DueLabel`), `HighestPriorityRule`
(dispatch, `AgeWeight`) — each equals a declarative form at its defaults. Setting the rule fills its parameter list
(change them as `FreeWeight = 0.5, DueLabel = due`; factors `<Element>.rule.<Field>`). A study may compare rules with
different parameters: each takes those it has (a shared name shares its value; the others keep their defaults). **A rule is named by its class
name** (or its full name when two share one; case-sensitive), e.g. `outputStrategy.rule = ShortestQueueRule`,
`requestOrderName = rule:HighestPriorityRule`; the `[ChoiceRule]` label is only shown. A rule reads only; state changes
stay in reactions.

**Each site has its own parameter list — a Queue has two:**

| Site | The rule | Its parameters |
|---|---|---|
| routing (any element) | `outputStrategy.rule` (with `outputStrategy.strategyType = Rule`) | `outputStrategy.ruleParameters` |
| release (a Queue) | `offerRule` | `ruleParameters` |
| dispatch (a team) | `requestOrderName = rule:X` | `ruleParameters` (of the team) |

A list set while its rule is empty, or a name its rule does not have, is a warning in `simulean_set`, `simulean_apply` and
`simulean_validate` (naming the other list when the name is its rule's).

## The escalation ladder

Express each decision at the **lowest rung that can express it**; move up one rung only when the rung below cannot.
The card's `scripts` (`simulean_card`) counts the model's decisions by rung.

| Rung | Use it for | Move up when | Example |
|---|---|---|---|
| 1. **Field / option** | the element has an option for the rule | no option says it | `outputStrategy.strategyType = ShortestQueue`, `offerOrder = AnyAccepted` |
| 2. **Expression** | a formula over the item, the element, the candidate or the model | the choice is among list entries or a team's requests, or a study compares named orders | `outputStrategy.scoreExpression = -out.content`; `offerSort = item.prio * 10 + age desc`; `inputStrategy.condition = element.open == 1` |
| 3. **Query / order** | what a puller takes, a list's order, a team's request order | something must change when an event happens | pull query `family == 'A' \| due`; team `namedOrders` + `requestOrderName` / `resourceOrderName` |
| 4. **Reaction** | a write on a signal: a property, a label, a stop, a release, a retry, a look | a choice needs memory across decisions or a look-ahead | on `ItemExited` of `Buffer`: `SetElementProperty open = 1` on `M2` |
| 5. **Choice rule** (C#) | the last rung: a class scoring each candidate of one site, read-only | — | `simulean_rule_new kind=routing name=NearestFreeCell why="BestScore cannot … because …"` |

A rule needs a `Why` (`[ChoiceRule(Why = …)]`; validate warns without one) and the check that the declarative form was
tried: write it once (rungs 1–4), run both with the same seed and compare. A rule that equals a primitive at its initial
parameters declares it (`[ChoiceRule(Equivalent = "…")]`) and validate warns when a model uses it so. When no rung
expresses a rule exactly, write **"not expressed (approximated by X)"** in the card's `assumptions`.
