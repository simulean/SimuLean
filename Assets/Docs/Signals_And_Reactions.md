# Signals and reactions

A **reaction** does something when an element of the model **signals** — an item enters or leaves it, it finishes a
process, its state changes, a stop starts or ends — or when the **clock** does (the run starts, every period, at a time),
and a **condition** holds. It reads as a sentence:

> **When** *Buffer*: an item enters, **if** `element.content >= 10` **→** stop *Source* until resumed

Reactions are model logic without code: stop a line when a buffer fills up and start it again when it drains, switch a
routing rule after a time, mark the items that went through a station, post an order to a list when stock runs low.

**To make one step by step**, or to see it finished: the tutorial *Signals and Reactions* (*SimuLean ▸ Tutorials*). A Supply → Buffer → Machine → Exit, the supply faster than the
machine. *Buffer full* (an item enters the Buffer, if `element.content >= 8` → stop the Supply) and *Buffer drained* (an item
leaves it, if `element.content <= 2` → resume the Supply) keep the buffer at 8 at most; without them it fills to its 100 places.

`Assets/SimuLean.Unity/Editor/Tests/Scenes/02_ChoiceLogic.unity` has a clock reaction *Flex Cell Shift* (every 1800 s, Set Element Property
`open = 1 - get('Flex Cell', 'open')`: the Flex Cell's admission `element.open == 1` wakes up by itself) and *Colour By
Family* (Set Item Look on *Item Exited* of Orders, one colour per `item.family`, prio 3 drawn larger).

`Assets/SimuLean.Unity/Editor/Tests/Scenes/05_Workshop.unity` has a reaction on *Wait Timed Out* (*Late Rush*: a rush order
rerouted after its max wait is labelled `late = 1` and counted in the queue's property `lateRush`).

## Creating one

- **From an element:** its inspector has a **Reactions** section — the reactions that listen to it or act on it, each a
  link that selects it — and **+ Reaction**, which creates one already listening to the element.
- **From the Library:** SimuLean window ▸ *Build ▸ Library* ▸ **Tools ▸ Logic ▸ Reaction**, then choose its elements.

Reactions sit in the model hierarchy's **Logic** group. Their name is the GameObject's.

## The parts

| Part | What it is |
|---|---|
| **Enabled** | Off: the reaction does nothing, and a run that ends when nothing is left does not wait for its times (a study can switch it). |
| **When ▸ Elements** | The elements it listens to (any number; not for clock signals). |
| **When ▸ Team members** | A resource team whose every member it listens to (optional, beside the elements; not for clock signals): see [A team's members](#a-teams-members). |
| **When ▸ Signal** | Of the elements: *Item Entered* (on a Combiner, also each component coming in on a component input), *Item Exited*, *Process Ended* (a station finished an item, before sending it on), *State Changed* (optionally **to** one state: `PROCESSING`, `BLOCKED`, `STOPPED`…), *Stopped* / *Resumed* (optionally stops in one state), *Wait Timed Out* (a wait reached its [max wait](Resource_Primitives.md#4-a-limit-on-any-wait-max-wait): `signal.kind` — `resource`, `queue`, `list_pull`, as the metrics `timeouts:<kind>` spell it —, `signal.waited`, `signal.action`; the item if any), *Process Started* (a station started an item's process: `signal.stay` = its duration), *Item Ready* (a Delay's item reached its time, before it tries to leave; no other element raises it, and a reaction to it is refused), *Item Blocked* (an item ready to leave was refused and waits; once per item), *Indexed* (a Paced Line moved on: once per vehicle, `signal.pitch` = its position from 0, `signal.stay` = the takt). Of a team's members: *Loading* / *Unloading* (a member starts to load / set down an item: the item, `signal.stay` = the load / unload time), *State Changed*, *Stopped*, *Resumed*. An entry into a Delay, a Multi-Server, a single-job station or a Paced Line carries `signal.stay` (what is left of the item's delay, process or takt). Of the clock: *Run Started*, *Every* (a period; the first time optional, else one period after the start), *At Time*, *At Times* (a list of times: it fires at each, in time order — the carrier cut-offs). Of a lane with photo-eyes: *Eye Blocked*, *Eye Cleared*, *Eye Jammed* (*Photo-eye* says which one; `signal.sensor`). Of a continuous-flow element: *Level Reached* (a tank's threshold crossed: `signal.threshold`, `signal.rising` = 1 up, 0 down, `signal.level`), *Full*, *Empty*, *Rate Changed* (it starts or stops moving material, or reaches or leaves its max rate: `signal.rate`). |
| **If ▸ Condition** | Optional. An [expression](Expressions.md) over the signal's item and element: `element.content >= 5`, `item.type == 'A'`, `now() > 3600`, `rand() < 0.1`, `get('Line 2', 'mode') == 1`, data tables. Empty = always. |
| **Do** | Its actions, in order (below). |
| **Advanced ▸ Timing** | *Next Event* (default) or *Immediate* (below). |

## Actions

| Action | Fields | Does |
|---|---|---|
| **Set Item Label** | Label, Value | `item.label = value` on the signal's item (item signals only: entered, exited, process ended, wait timed out). |
| **Set Element Property** | Element (empty = the one that signalled), Property, Value | Sets a property of an element. Routing, admission and time expressions read it — `element.mode`, `get('Router', 'lane')` — so a reaction changes the model's behaviour. |
| **Stop** | Of (Element / Team members), Element or Team + Members, State, Mode, Duration, Group | Stops the element, or *Members* of a resource team (0 = all; the last ones still working) — the downtime mechanism: its state (`OFF_SHIFT` for members sent off), *Immediate* pauses the work in progress, *After Current* lets it finish. For *Duration* time units, or — 0 — until a **Resume** of its group. |
| **Resume** | Of, Element or Team + Members, Group | Ends the stops **reactions** started on the element **in its group**, or calls back *Members* of the team that group sent off (in the order they were sent off) — whichever reaction stopped them; never a downtime's stops. |
| **Push To List** | List, Value | Pushes the value to a model list (an order, a request). |
| **Release** | Queue released on command or Stacker (empty = the one that signalled), How many / position | A Queue: releases that many items (empty = 1) from a [Queue released on command](../../docs/guide/elements.md#queue): orders every period (*Every* signal), or a kanban — one released for each item that leaves the station (*Item Exited*). A [Stacker](../../docs/guide/elements.md#stacker): closes the stack on that position (0-based; empty = every open stack) even if partial and sends it on — roll cages released at the carrier cut-offs (*At Times*); always with *Timing* ▸ *Next Event*. |
| **Set Item Look** | Change colour + Colour, Scale (0 = keep), Fill label, Fill capacity | Changes how the signal's item looks in the 3D view (item signals only): its colour (settings `actions[i].color`: `#RRGGBB`, `#RRGGBBAA`, `#RGB` or a name — `red`, `green`, `blue`, `yellow`, `orange`…) and / or the scale of its visual (`actions[i].scale`, a factor of its own size). **View only:** not a label, nothing scheduled, every result identical; headless runs ignore it. The items it carries keep their own look, a new visual of the item (a station's output look) gets it again, and the item's size labels do not change. Use *Only if* for a colour per case (`item.type == 'B'` → orange). **Variant** (the value): a material of the item's model by name — `'Primer'`, or `item.colour` to pick it by a label — listed in the scene's *Item Materials* tool (for a model of material `M`, the variant `V` is `M_V`: `CarBody_Primer`); an unknown name shows the model's own. **Fill** (`actions[i].fillLabel`, `actions[i].fillCapacity`): a container whose content is counted in labels rather than carried — a stock tote's `stock_<sku>` units — shows a fill level inside it: the label's value (or, for a prefix ending in `*` such as `stock_*`, the sum of its numeric labels) against the capacity (absent = the item's `capacity` label), redrawn whenever those labels change (a decant fills it, picks empty it). Empty = no fill (the default). |
| **Set Item Model** | Model, Mode (Replace / Add Inside), Keep scale (Replace), Scale (Add Inside; 0 = fitted) | Gives the signal's item a 3D model — a library model or any prefab (settings `actions[i].model`, the model's name as `simulean_place_model` names it; item signals only). **Replace** swaps the item's model where its visual is (the items it carries move to the new one; *Keep scale* keeps the former visual's size). **Add Inside** shows the model inside the item: centred on its footprint, resting on its inner floor (a tote's, a roll cage's; a pallet's top) or on the pieces already inside, fitted inside with a small margin — or scaled by *Scale*, a factor of the model's own size; each firing adds one more piece, which keeps its own colour. Example: on *Item Entered* at the take-away conveyor, add a carton (`WarehouseLoadUnits/CardboardCarton_400x300x250`) inside the order tote. **View only**, as *Set Item Look*: every result identical, headless runs ignore it; the model stays with the item, so a visual it gets later shows it too. |
| **Move Item** | To place, Via, Motion (Auto / Square; with `simulean_set`), Duration | Moves the signal's item in the 3D view to a place of the element's model: a socket or node (`Place_Occupant_Stand_0`, `Table`), `Exit`, `MySlot`, `Next.Take`, or an expression (`item.bay`, `item.lane == 1 ? 'Slot_1' : 'Slot_2'`); straight (*Motion* Auto), or through waypoints (*Via*: `Path_*` — every node so named, by its number — or `A\|B`), or *Square*: across the element's flow onto the place's line, then along it — never diagonally (a body leaving a bank lane straight into a booth; no *Via*). **Visual action** (below). |
| **Turn Item** | Turn (Flow / To Place / Rotate), To place, Angle, Axis, Duration | Turns the item to the flow, to a place's heading (+X) or by an angle. Visual action. |
| **Animate Part** | Part, Motion (Rotate / Translate / To Place), Amount, Axis, Return after, Duration | Moves a named node of the element's own model — a table turning 90°, a lift rising 2 m, a hanger tilting —, eased, and back to its rest pose after if asked. *Translate* with a place and no amount moves along *Axis* only, until the item the part carries (else the part's own pivot) is level with the place there — a crane's travel, lift and forks reaching the item's slot (`MySlot`) one axis each; the place `Rest` is the part's rest pose. Visual action. |
| **Attach Item** / **Detach Item** | Part | The item rides the part (a turntable, a lift) from now on, its pose continuous; detached, it stays where it is drawn. Instant. Visual action. |
| **Show Part** / **Hide Part** | Part | Shows / hides a node of the element's model (a door, a lamp). Instant. Visual action. |
| **Effect** | Effect, At part, Duration | Plays a particle / light cue (sparks, spray) at a part for its duration. Visual action. |
| **Set Rate** / **Set Fractions** / **Bypass** | Element, Value / Fractions | Continuous flow (choose the action in the Inspector; its element and its value are set with `simulean_set` for now): a flow element's max rate from now on, a split's shares (one per output), a processing unit passed through (Value empty or true = on). |
| **Retry** | Element (empty = the one that signalled) | Offers the element again the items waiting for it upstream, so its admission condition is evaluated again — for a condition over something that changes with no event (`now()`, a table, a team's state, a time-weighted statistic); a property write, an element's content (`content('Buffer') < 5`) and a list's content need none. |

A **Value** is a number (`3`) or an expression (`item.weight * 2`, `'red'`, `now()`).

### Waiting, holding and messages

Four actions let a reaction coordinate elements that do not know about each other — a vehicle that waits under a crane
until the crane has taken its container, a check that must answer before a job goes on:

| Action | Fields | Does |
|---|---|---|
| **Send Message** | Message, Of (Element / Team members), Value | Sends a message by its name with the signal's item and a value (`signal.value`). Sent to an element or a team, only the reactions listening for them hear it; sent to nobody in particular, every reaction listening to that message does. Heard as the next event. |
| **Wait For Signal** | Wait for, Message, Of, Until, Timeout | The actions after it wait until a signal of the element or the team's members — or a message — meets *Until* (empty = the first one). In *Until*, `item` and `element` are this firing's, `waited` is the waited signal's item and `signal` what it carries: `waited.id == item.id`, `signal.value == item.id`. Each firing waits on its own (ten vehicles, ten waits). With a timeout the rest runs anyway when it runs out, with `signal.timedOut` = 1 (an *Only if* can tell); a message for that item that comes later changes nothing, and the run says at its end how many did. The actions after it read the signal that released it: `waited.x` (its item), `signal.waitedValue` (a message's value), `signal.waitedSource`. |
| **Hold** | Element (empty = the one that signalled), State, Group | Holds the element or the team's member where it is — its work paused, no new request taken — in its own state (`WAITING_HANDOVER`; default `HELD`), until a *Release Hold*. Its time counts in that state, so utilisation and time per state stay right. A *Resume* never ends a hold. |
| **Release Hold** | Element (empty = the one that signalled), Group | Ends the hold. |

A reaction can listen to a message: signal **Message** and its name (always heard as the next event: its timing stays *Next Event*). With elements or a team as sources it hears the
messages sent to them and those sent to nobody in particular; without sources, every message of that name. A message
nobody listens to, or one listened to that nobody sends, is warned when the model is built (a misspelt name, usually);
a message that answers itself at one time (more than 100 000) stops the run naming it.

*The hand-over* (the reference model `reaction_handover`): on a carrier's **Unloading** — *Hold* (state
`WAITING_HANDOVER`), *Send Message* `arrived` with `item.id`, *Wait For Signal* Message `cleared` until
`signal.value == item.id` (timeout 3), *Release Hold*. Another reaction listens to `arrived`, waits for the next item to
leave the station and sends `cleared` with `signal.value`.

### Visual actions

The visual actions (*Move Item*, *Turn Item*, *Animate Part*, *Attach* / *Detach Item*, *Show* / *Hide Part*, *Effect*)
dress a base element as a specialised machine — a turntable, a lift, a paint booth — without code: the element's logic
and statistics stay those of the base element, the reaction only says what the picture does.

- **Timing.** Each timed action has a **Duration mode**: *Seconds* (model time), *Fraction* of the stay known at the
  signal (`signal.stay`: a Delay's delay, a process time, a takt; only on *Item Entered* of an element that knows it,
  *Process Started* and *Indexed* — refused at build elsewhere), *Speed* (m/s, or degrees/s for a turn — a turn alongside a move timed by a speed turns over the move), or *Rest* (until
  the next action's signal or the item's exit); and an **Ease**. The actions of a reaction run **in order**; *With
  previous* runs one alongside the action before. A part does one thing at a time: an action that needs a busy part
  waits for it.
- **View only.** A reaction is **either view only** (looks, models, visual actions) **or a model reaction**: the build
  refuses a mix — split it into two reactions on the same signal. A view-only reaction never schedules an event of its own: it
  runs in the step that raised the signal, or — *Next Event* — right after a model reaction built before it on the same
  signal (so it sees the labels that reaction wrote). Its visual actions reach the 3D view only, and a run without a view
  (headless, a study, the runner) does not even listen — its *fired* count is then 0. The model's results and event
  counts are the same with or without them, and their fields are never study factors.
- **Names.** A part or place is a node name of the own model of the element listened to (*Target* is not used: for a part of
  another element, listen to that one); one the model lacks is warned by the check and when the run starts, with the model's
  node names. A translation is in metres, whatever the scale of what the part is under. `Exit` is the model's `Way_Out` (else the element's downstream end),
  `MySlot` the place the element's own view gives the item (for a part: that item's slot), `Next.Take` where the next
  element (the first connected) takes it in, and for a part `Rest` its rest pose. A Paced Line has no sockets: its
  `Exit` is a vehicle's bottom on its last pitch, its take point on its first.
- **How it is drawn.** In a scene run the *visual stage* draws each firing as a chain in model time: fixed durations
  first, fractions scaled into the stay, *Rest* the remainder; a chain longer than the stay is compressed to fit. The
  time an item waits for a busy part comes out of *Rest*. A move to a socket another item still stands on (drawn there
  by the element after it) waits until that item has cleared it, but starts at the latest when its steps would no
  longer fit the stay left. A move to `MySlot` on a moving conveyor follows the item's place along the lane and ends
  on it. The model wins: an item that leaves before its chain ends is
  let go where it is drawn (a chain on *Item Exited* carries it on for a moment); part actions after the item's (a
  table turning back) go on after it left. An item a chain has drawn stays where it was left — blocked, it holds there —
  until it leaves, unless the chain ends with *Move Item* to `MySlot`, which hands it back to the element's own view.
  The element's own view never places an item a chain is drawing, and a model without visual reactions is drawn exactly
  as before.
- **Ride-in** (a recipe, never a default): a reaction on the element's *Item Entered* with one action, *Move Item* to
  `MySlot`, *Speed* 1.5 m/s — the item rides from where it was drawn to its place and is handed back.
- A **stacker crane** is not drawn by reactions: its moves take time, so it is a resource team whose member carries the
  items (the Automotive *Selectivity Bank*'s crane takes and sets down each body at its compartment).

> **When** *Transfer* (a Delay): an item enters **→** move item to `Table` (0.25 of the stay) · attach item to `Table` ·
> animate `Table` rotate 90 (0.15 of the stay) · detach item · move item to `Exit` (the rest)

Every action has an optional **Only if**: an expression checked when its turn comes, after the actions before it. One
reaction can then *decrement, then stop if zero*:

> **When** *Line*: a process ends (*Immediate*) **→** set `element.left = element.left - 1`; **only if**
> `element.left <= 0`: stop *Line* (*After Current*, group `orders`)

**Groups.** A stop belongs to a **Group** (empty = the default one) and a resume ends only the stops of its group. Give
independent controls of one element their own groups — orders opening and closing a station (`orders`), an incident
stopping it (`incident`) — so an order arriving during the incident does not restart the station: it runs again only
when no stop is left. Team members likewise: a stop takes members no group has stopped, a resume calls back only its
group's.

**A property change opens a gate by itself.** When *Set Element Property* (or any write)
changes a property that an admission condition reads (`element.open == 1`, `get('Gate', 'open') == 1`), the items that
condition refused are offered again at the same time, after the reaction's actions — no Stop + Resume poke. Which
properties wake which elements is known when the model is built, so other writes cost nothing. The same holds for what an
element or a list holds: a condition reading `element.content`, `content('Buffer')`, `origin.content`, `count('L', …)` or
`list('L', 'content')` is evaluated again whenever an item enters or leaves that element or the list is pushed or pulled.
A condition over something that changes with no event (`now() >= 480`, a table, a team's state, a time-weighted
statistic) is not evaluated again by itself: add a **Retry** of the receiver to a reaction on what changes it. A max wait is not a gate: it gives up or reroutes at its limit.

### A team's members

A vehicle, a crane or a person carrying an item is a member of a resource team, not an element: it raises no *Item
Entered* or *Item Exited*. A reaction listens to every member of a team with **When ▸ Team members** (setting
`sourceTeam`). The members signal *Loading* and *Unloading* — once per item, when the load or unload starts, with the
item and `signal.stay` = its time —, *State Changed* (`LOADING`, `TRAVELING_LOADED`, `IDLE`…), *Stopped* and *Resumed*.
`element` is the member that signalled.

The usual use is a look: a part of the member's own model moves with the work. A lifting AGV raises its deck while it
loads and lowers it while it sets the box down:

> **When** a member of *AGV*: loading **→** animate `Deck` translate 0.3 along Y (a fraction 1 of the stay)
>
> **When** a member of *AGV*: unloading **→** animate `Deck` to place `Rest` (a fraction 1 of the stay)

On members, the visual actions are those of the member's parts — *Animate Part*, *Show* / *Hide Part*, *Effect*; the item
is drawn by the member's own view, so *Move* / *Turn* / *Attach* / *Detach Item* are refused. Model actions (a label, a
property, a stop of the member) work as on an element.

### Clock signals

A clock signal has no element of its own: its actions name the element or team they act on, and its condition reads
elements by name — `content('Buffer') > 10`, `get('Line', 'mode') == 1`. Examples:

> **Every** 86400 **from** 79200 **→** stop 2 of *Operators* (`OFF_SHIFT`) for 28800 — a night shift with two fewer
> operators.
>
> **When** *Queue*: an item enters, **if** `element.content >= 10` **→** resume 1 of *Operators* — call one back when the
> queue grows.

## Timing

By default a reaction runs **right after** the step that signalled, at the same time (a zero-delay
event). The model is then consistent — the item has finished entering, the station has started — and the order is the
same in every run with the same seed. **Immediate** runs inside that step, before anything else moves; use it only when
the reaction must see that instant's state — e.g. to stop a station at *Process Ended* before it takes the next item (a
*Next Event* stop arrives once it already has: *After Current* then waits for that item too).

**Order.** Reactions on the same signal of the same element run in the order they were built (the order of the
reaction components in the scene's hierarchy, of `Reactions` in a config): the *Immediate* ones during the step, then
the *Next Event* ones, in that same order. To sequence dependent actions, prefer one reaction with *Only if* to relying
on that order.

Random functions in a reaction (`rand()`, `pick()`…) draw from the reaction's own stream (`reaction:<name>/expr`, shared by
its condition and its action values): adding a reaction does not change the numbers the elements draw.

What an expression of a reaction reads depends on its signal (the contexts of [Expressions](Expressions.md)): on an item
signal `item.x`, `element.x` (the signalling element) and `signal.x`, a bare name being an item label; on an element
signal (state changed, stops…) `element.x` and `signal.x`; on a time signal only `signal.x` — and, on every signal, other
elements, teams and lists by name (`get('Line 2', 'mode')`, `stat('M1', 'utilization')`, `team('Ops', 'free')`). A root the
signal does not carry fails when the model is built, as does an element, property or statistic name the model does not
have; an element property a reaction sets counts as declared. A machine's state is `get('M1', 'state') == 'IDLE'` — no
reaction is needed to keep it in a property.

## Seeing it work

**In the editor:** the SimuLean connection lines (the Connect tool, Shift+C, and the drawing of the selection) show each
reaction in purple, dotted: a line from every element it listens to, and one to every element or team it acts on.
The Connect tool also links an element to a reaction (it then listens to it). A team's inspector lists the reactions that
send its members off or call them back.

**In Play,** the element inspector panel (click an element) lists, under **Reactions**, each reaction of the element with
how many times it fired, how many times its condition was not met, and when it last fired with which item. The
reaction's own inspector shows the same under *This run*, and the element's **Reactions** section shows the count.

A problem in a reaction stops the run with an error naming it (e.g. an expression reading a table that does not exist).
The inspector warns before: no elements, no actions, an expression that does not parse, a label on a signal without an
item, a missing name, value or list.

## In the results

Each reaction is in the run's results (the *Reactions* sheet of the exports, scope `Reaction`): **`fired`** — how many
times its actions ran — and **`not_met`** — how many signals its condition turned down —, counted after the warm-up like
every other statistic. A reaction that waits also has **`waiting`** (firings still waiting at the end: a wait never
answered is a stall to look at) and **`timed_out`** (waits that ran out of time). A study or the optimiser reads them as metrics: `reaction:Buffer full.fired`, or
*Metrics ▸ Reaction* in the Experimenter and the Optimizer.

## In studies

The Experimenter and the Optimizer offer a reaction's **Enabled** (`reactionEnabled`) and the **numbers** of its actions (a value that is a
plain number, a stop's duration): *Parameters ▸ Reaction*. In a study by code or through the MCP:

```
reaction:Buffer full.reactionEnabled=true|false
reaction:Switch lane.actions[0].value=0|1     (the first action's value)
reaction:Buffer full.actions[0].duration=5|10 (its stop duration)
reaction:Night shift.period=43200|86400      (a clock signal's period; also firstTime, atTime, atTimes)
reaction:Call one more.actions[0].count=1|2   (members sent off / called back)
```

What the reaction *is* — its signal, its actions, their elements and expressions — is its design, not a parameter.

Through the Unity MCP: `simulean_add_element type=Reaction`, then `simulean_set` — `sources`, `signal`, `condition`,
and the actions by index: `actions[0].kind=Stop`, `actions[0].target=Source` (an index past the end adds an action).

## Headless and code

The scene is extracted as a `ReactionConfig` (`SimulationConfig.Reactions`) and built by the engine
(`ReactionBuilder`), so a headless run, a study and Play behave the same. In code:

```csharp
var r = new ReactionConfig("Buffer full", "buffer");          // listens to the element with id "buffer"
r.Set("condition", "element.content >= 10");
r.AddAction("Stop", target: "source");                        // until a Resume
config.Reactions.Add(r);
```

Engine: `SimuLean.Signals` (`SignalHub` on `SimContext.Signals`, `Reaction`); architecture §3.21.
