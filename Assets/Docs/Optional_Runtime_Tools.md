# Optional runtime tools (clock pacing, camera, HUD, element inspector, floor plan, building kit)

A new scene comes with the clock, the runtime HUD, the element inspector, the navigation camera, the visual detail and a floor (*SimuLean ▸ Set Up Scene*
adds what a scene lacks; *Settings ▸ Set up new scenes automatically* switches it off). The rest you add when you want it. None of them changes the results of a run. Architecture:
`docs/architecture.md` §4.3, §4.7.1, §4.7.2, §4.8, §4.9.

| Tool | Where | Enable it by |
|---|---|---|
| Paced / maximum-speed clock | `UnitySimClock` | inspector foldout *Optional runtime features*: *Frame Budget (ms)* > 0; *Run As Fast As Possible* under *Simulation Controls* (Edit or Play mode) or `clock.RunAsFastAsPossible = true` |
| Headless run (results only) | `UnitySimClock` | *Run Headless* button under *Headless Run*: runs the scene to the end without views on a worker thread and shows a per-element table (CSV export) |
| Auto start, Esc behaviour | `UnitySimClock` | *Auto Start On Play*; *Escape Quits* (default on) |
| Reproducible runs (seed) | `UnitySimClock` | inspector *Random Numbers*: *Seed Mode* = *Fixed*, or **Keep** the last run's seed (also on the HUD) |
| Orbit camera + picking | `Core/Camera/SimCameraController` | added to the main camera by *Set Up Scene* |
| Runtime HUD | `Hud/SimHud` | added with the clock (*Set Up Scene*); *Customize* in Play |
| Element inspector | `Inspector/ElementInspector` (drawn by the HUD's drawer) | added with the clock; by hand, *Add Component → SimuLean → Runtime → Element Inspector* |
| Floor-plan underlay | `Visuals/FloorPlanUnderlay` | *SimuLean ▸ Floor Plan from a Drawing…*, or *Add Component → SimuLean → Visuals → Floor Plan Underlay* + a picture |
| Walls, columns, crane | `Visuals/Building/*` | *GameObject → SimuLean → Visuals → Building* menu |
| 3D models | `Art/Models/{Forklift, RailShuttle, OverheadCrane, IndustrialBuilding}` | drag the FBX / use them from your `IVElement` |

## Clock pacing (large speed-ups)

The real-time loop advances the simulation to `(Time.time − start) × TimeScale` once per frame. Up to
the visual detail's threshold (×60 by default) it catches up in full; above it a frame keeps to a 40 ms
budget and a model that cannot keep up drops the lag, so the view never freezes at the speed slider's
top. **Paced mode** (*Frame Budget (ms)* > 0) advances in slices until the frame's wall-clock budget is
used and drops the lag at every speed; both size their slices from the model's measured cost; **maximum speed** (`RunAsFastAsPossible`) ignores `TimeScale` and runs as far as
the budget allows every frame (default 40 ms). `EffectiveSpeed` reports the achieved sim-units per
real second. Change the speed while running with the `TimeScale` property (continuous, does not
throttle the frame rate).

**Play at high speed in Release.** The editor compiles scripts in *Debug* by default (the bug icon at the
bottom right of the editor): the engine then runs about three times slower in Play than in a headless
run. Switch the editor to *Release* for long runs at high speed (it is a setting of your editor, not of
the project); switch back to *Debug* to step through code.

To get only the results, faster still, use **Run Headless** instead: the scene is extracted
(max time, warm-up, seed, calendar from the clock), rebuilt without views and run on a worker
thread, in Edit or Play mode; the scene itself does not move. It uses the clock's seed (see *Seed* below).

**Where a slow start goes.** Every run in Play logs one console line, `[SimuLean] Start-up of '<scene>' … ms:`,
with the time of each phase: the scene's extraction, the model's tables, elements, resources and wiring, the
checks, binding, each element's start by type (a storage's initial stock shows there), the views and the first
frame's advance. The same breakdown is kept in the clock's `LastStartup`. Measuring only: results do not change.

## Seed (reproducible runs)

Every element draws its random numbers from its own stream, derived from the **model seed** and the
element's name, so adding or removing an element does not change the numbers the others draw, and a
headless run of the same model with the same seed draws the same numbers per element.

- *Seed Mode* **Random each run** (default): a new seed is drawn before every Run / Restart. It is
  shown in the inspector (*Seed of the last run*), in the HUD and in the Console, so a run can be
  reproduced: press **Keep** to switch to *Fixed* with that seed.
- *Seed Mode* **Fixed**: every run uses *Seed* (exported as the headless seed).
- **New** draws a new random seed and fixes it (you see it before running).
- In the HUD, typing a number in the *Seed* field fixes it for the next run; the *random* toggle
  goes back to a new seed each run; **Restart** reruns with the seed shown.
- Seed changes made during Play mode (Keep / New / typed) are kept when Play mode ends.

## Camera and HUD

- `SimCameraController` (map-like): left- or middle-drag grab-pans (the grabbed ground point
  stays under the cursor; `leftDragPans` off keeps left for selection only), right-drag orbits
  about the ground point at the screen centre, the wheel zooms towards the cursor by a constant
  ratio per notch (never below `minHeight`), W A S D / arrows pan and Q/E move down/up at a speed
  proportional to the camera height (Shift faster); left-click without drag selects, F frames the
  selection, 1–9 preset views (`presets`), R reset (`resetKey`, `presetKeys` to disable the
  number keys). Light smoothing (`smoothTime`) in unscaled time. `SelectionChanged` event.
  Check: menu *SimuLean ▸ Maintenance ▸ Camera Controller Check*.
- `SimHud` (the runtime HUD): a top bar with the SimuLean logo, the model, the run state, date / sim time, Restart,
  Run / Pause (Space), speed presets (+/− ×2 / ×0.5), the seed menu (see *Seed* above), camera views, *Customize* and
  help (H); a strip of KPI tiles (the clock's *KPI Display* records give label, unit, format, target and trend: a tile
  is coloured and labelled on / near / off target and shows its recent history; without records the model's KPIs, and
  without KPIs output, output per hour, WIP, time in system and the likely bottleneck); **Flow · bottlenecks** — the
  stations ranked by the share of time they were working (busy, setting up, down), each with its time per state, the
  likely bottleneck marked and explained (click a row to select and frame it); **Queues · WIP** — buffers and lists,
  fullest first, against their capacity; **Teams** — click a team for its statistics (busy, free, requests waiting,
  utilisation, each member's state), its ▸ to list its members (click one for its own); the legend of the states in
  use; names over the model (N) and the connections (C). The lists show a few rows and hold up to 30: the **mouse
  wheel** over a list scrolls it and a thin scrollbar says there is more. **Choose the strip's KPIs**: the tile at the
  end of the KPI strip (*+N more*, or ⋯) — or *Customize ▸ Its KPIs ▸ Choose…* — lists every KPI with its value,
  target and status; switch one On or Off, drag ⋮⋮ to reorder (or drag a tile along the strip). Once you choose, the
  strip shows exactly your KPIs in your order; *Automatic* goes back to the default choice, *Keep in the scene* keeps
  it (save the scene). *Customize* switches the preset, dark / light, density and
  each panel (it scrolls when taller than the screen); the same settings are on the component (*Profile*). The presets:
  - **Standard** (the default) — top bar, KPI strip (6 tiles), flow · bottlenecks (8 stations shown), queues (5), teams
    and downtime when the model has them, legend and charts;
  - **Minimal** — top bar, KPI strip and legend only;
  - **Analyst** — every panel with more rows: 12 stations and 8 queues shown, 8 KPI tiles.
  A preset sets all of these, so going back to Standard restores it exactly; theme, density, the model kind, names,
  state dots, connections and pins stay as you set them. Built with UI Toolkit, so it scales with the screen and a
  player build shows it. The clock is a framed chip on one line: the time, the run state as a small badge, the progress
  bar (the warm-up's end marked) and how far the run is. On a narrow or tall window the top bar drops the model's subtitle first,
  then the model's name (its tooltip keeps both), then the state and progress texts (their dot and bar stay) — never
  overlapping. The element panel starts below the KPI strip.
- **Names are shortcuts**: with *Names* on, click an element's name over the model to open its statistics in the
  inspector (the camera does not move).
- **Traffic heat map**: in a model with a transport network under traffic control and a *Congestion Heat Map* in the
  scene, *Customize ▸ Over the model ▸ Traffic heat map* switches it (also key T) and chooses what colours the tracks
  (mean occupancy, occupancy now, waits, time waited); its legend joins the HUD's legend bar (by key as by the menu).
  Without the component
  (*Run-time views ▸ Congestion Heat Map*, add it in the scene) or without traffic the switch is not shown.
- **Footfall map**: in a model with a walk grid and a *Footfall Map* in the scene, *Customize ▸ Over the model ▸
  Footfall map* switches it from the start of the run (also key G) and chooses what colours the floor (passes, mean
  occupancy) and whose walks (everybody, or one walker); with several walk grids, the one switch drives every map. Its
  legend joins the HUD's legend bar too.
- Over the model the HUD shows a **dot in each station's state colour** (*Customize ▸ State dots*: none, stations, all);
  the element of the row under the mouse, the selection and the likely bottleneck are ringed. An **Element Label** can
  show live values: `{util}`, `{state}`, `{content}`, `{output}`, `{kpi:oee}`, `{metric:Exit.output}`, `{wip}`.
- The **Data** tab of the HUD lists the tables the model reads (origin, size, and the elements, teams, downtimes or KPIs
  that read each one), previews a table as the run read it and exports it, opens its file's folder, and exports the
  run's results (CSV, JSON, Excel) to the project's results folder.
- A **Dashboard** (*Analysis ▸ Dashboard*) shows its charts in the HUD's charts strip along the bottom (‹ › page through
  them, – hides them). *Customize ▸ Keep in the scene* keeps what you changed in Play (save the scene afterwards).
  A Gantt with *Last* set (the last time units) follows the run; a task Gantt has a row per place while its tasks do not all fit (*Rows*).
- Click the clock in the HUD's top bar for **Run settings**: a speed slider, the run length (an end date with a calendar,
  else a length in s, min, h or d) and the warm-up (from the next run once a run has started); and **Run headless**,
  which runs the model to the end without the 3D view — much faster —, shows its results in the panels, exports them
  to Excel and goes *Back to live* (the paused run resumes).

## Element inspector

Click an element (via `SimCameraController`, or a raycast from the main camera when there is none)
to open the panel. A **Storage System** opens from any of its cells — also cells on a transport network's nodes, with
no rack of their own — and from a load stored in it: its occupancy (positions used, lanes full / empty), put-aways,
retrievals and relocations. Click a stored load **again** (or Shift-click it) to see the **load itself**; a load out of
its lane (a pod on a robot, a part on a conveyor) opens at once: where it is (its storage lane, the element it is in),
or the element where it waits, who carries it, its age, its **stock** per SKU (the labels a picking station reads, e.g. `stock_A`; a SKU the load does
not hold — a negative stock in its data — is not listed, one held but run out shows 0) and its other labels (a pod's
face). Rows for items come from contributors that
also implement `IItemInspectorContributor`. The element panel shows:

- **KPIs** — state, active stops, content, free capacity (or occupied length for a
  `LengthLimitedQueue`), input / output and rates, time-weighted content average and max, stay
  times, utilisation (the share of time processing; a Multi-Server: the mean of its slots), stops, time per state.
  A **Sink** holds nothing and does no work: it shows what it received, the time its items spent in the system and its
  stops, and no charts. A team member that carries several loads lists the first three and how many more. The subtitle is the
  type's name in the Library; a part of a sorter or a carousel is shown under the name of the whole, with which part it is.
- **Charts** — state split per period (per calendar day when the clock has a start date, else
  *MaxTime / 40*), cumulative split, content mean / max over the run and in the recent buckets.
- **Detail** — type, scene object, capacity / lane set-up, strategies, calendar.

It is **read-only**: it only reads the Link-layer statistics, state logs and the time-weighted
content integral once per frame, so simulation results are identical with or without it. Settings:
`refreshHz` (default 4), `recordHistory`, `historyBucket` / `statePeriod` (0 = automatic),
`closeKey` (default Esc; the clock's Esc-quits is suppressed that frame). Times without a start date are in the clock's
time unit (*Seconds Per Unit*).

**Adding model-specific rows** — implement `IElementInspectorContributor` (or derive from
`ElementInspectorContributor`):

```csharp
public class MyLineRows : ElementInspectorContributor
{
    public override bool Supports(Element e) => e is MyLine;
    public override void AddKpis(Element e, ElementInspectorContext c, List<InspectorRow> rows)
    {
        var line = (MyLine)e;
        rows.Add(InspectorRow.H("Line"));
        rows.Add(new InspectorRow("Good parts", ElementInspectorContext.N(line.GoodParts), c.Rate(line.GoodParts)));
    }
}
```

Put it on the element's GameObject (picked up automatically), list it in the panel's
`contributors`, or call `ElementInspector.RegisterContributor(...)` from code. Contributors
must not change the model.

Only the elements in the panel's **Inspectable Elements** list open it when clicked. The list fills
itself with every element of the scene (also the ones you create later); remove an element by hand
or press **Clear** and it is not added again — **Add All Scene Elements** lists everything again.

## Floor-plan underlay

From a DXF: *SimuLean ▸ Floor Plan from a Drawing…*. It shows the drawing, its size in metres and its layers; *Place It* makes the picture, keeps it in the folder of the model and lays it under the scene.
Bringing it again takes the place of the plan that there was, where it stands. It reads the text form of DXF; for a DWG or a binary DXF, use *Save As* in your CAD program.

With a script, for a DWG, labels or a style for each group of layers:

1. Make the texture with `Tools/FloorPlan/make_floor_texture.py` (README there: LibreDWG for DWG,
   configurable layer styles, `--list-layers`).
2. Import the PNG (sRGB off, mipmaps on, single channel) and add *Floor Plan Underlay*; assign
   `texture` and `placementJson`.
3. Align with `drawingOrigin` (drawing point at the GameObject origin) and the GameObject
   position / rotation; tune colour, opacity, `toggleKey` (default P).

Any picture serves too (a photo, a map): turn on *Picture*, which keeps its colours, and say in *Drawing Rect* the metres it covers.
*Show In Editor* draws it without Play. Under roads imported from a map it is placed for you: [Road_Networks.md](Road_Networks.md), *See the map under the roads*.

Drawings are often confidential: keep them and the generated texture out of shared repositories.

## Building kit and models

`UnityModularWall`, `UnitySteelColumn`, `UnityModularStrip` (beams, crane runways) and
`UnityOverheadCrane` assemble layouts from the kit FBXs — set sizes and press *Rebuild* (never scale
the GameObject). `UnityIndustrialDoor` animates doors; `UnityOverheadCrane.MoveTo / MoveHookTo`
animate the crane. They are visual only (no `SElement`). The model import conventions are applied
by `SimuLeanModelPostprocessor` to library folders only (`<Folder>/<Folder>_Albedo.png`); models are
regenerated with the Blender scripts in `Tools/Blender/`.

## Element Label

SimuLean window ▸ *Settings ▸ Run-time views ▸ Element Label* (or *Add Component ▸ SimuLean ▸ Element Label*), on an
element or on its own GameObject:

- **On an element** (the component on the element or on a child): `text` with `{n}` — what the element holds now — and
  `{name}`, e.g. `{n} patients waiting (at home)`. Tick **Hide items** to draw the element as a number instead of a crowd
  (the items still flow; only their drawing is off). Untick **Show text** to hide the items without drawing any text (an
  element that is not on the floor: an order list, a batch header).
- **Without an element**: a zone label ("Waiting room", "Diagnostic unit").
- **Facing**: *Camera* (upright, always readable) or *Floor* (lying on the floor, read from above). A recording camera can
  be set with `UnityElementLabel.ViewCamera`.

It is a view: the run is the same with or without it.


## Speed Profile and Recorder

SimuLean window ▸ *Settings ▸ Run-time views*:

- **Speed Profile** — the playback speed by the model's calendar: *Open Hours* (e.g. `Mon-Fri 08:00-15:00`) at *Open
  Speed*, the rest at *Closed Speed* (nights and weekends fly by), and *Walking Speed* while someone walks (at most
  *Max Slow Seconds* per walk). Speeds are model time units per second (with the model in hours, 0.08 ≈ 5 minutes per
  second).
- **Recorder** — a demo video in Play mode: *Start At* (a model date; the clock runs there first, without recording),
  then the *Shots*, at *Fps* and the frame size. Each shot has a **framing** — *Fixed* (a camera position, taken from the
  Scene view), *Pose* (an empty GameObject), *Element* (an element seen from a *Distance*, *Elevation* and *Azimuth*: it
  follows the element when the layout changes) or *Orbit* (the same, turning *Orbit Degrees* during the shot) — its
  *Seconds*, *Glide* (a smooth curve from where the previous shot ended; *Glide Seconds*, 0 = the whole shot) and a
  caption *Title* / *Subtitle*. In the inspector: **Add shot from view** (where the Scene view looks now), **Frame
  selection** (the selected element at the Scene view's angle and distance), *View* / *Set* per shot and a *Preview*
  slider along the fly-path (drawn in the Scene view while the Recorder is selected).
  **The runtime HUD in the video** (*Show Hud*, on by default; *Hud Preset*, Presentation): the KPI tiles, the state
  legend, the shot's title band, the clock and the SimuLean icon, drawn over each frame. Per shot: *Hud* (a preset, or
  `none` for a clean picture), *Kpis* (shown first), *Charts* (trend charts bottom right: KPI names or metric paths;
  the clock's *Series Interval* must be set) and *Focus* (the elements the shot is about: ringed and named, the rest
  dimmed). **Views per shot** (*Views*, `simulean_record_shot views=`): optional views switched for that shot only and
  put back after it — `Congestion Heat Map` shown, `-Element Label` (or `Name=off`) hidden, separated by `;`, a view by its
  Library name or component type (e.g. the heat map in the second shot only). *End Card Seconds* (0 = none) closes the video on the wordmark, *End Card Title* and the headline KPIs.
  Without the HUD, **captions** are burnt into the video instead: the shot's title, the model date and time (top right; *Clock Format*, *Culture*
  e.g. `es-ES`) and *Live Values*, lines such as `{content:Waiting Room} patients waiting` (`{content:X}`, `{input:X}`,
  `{output:X}` of an element by name, `{time}`, `{shot}`).
  **Output**: *Mp4* — Unity's own encoder, nothing to install — or *Ffmpeg* (JPG frames encoded by ffmpeg on the PATH
  or *Ffmpeg Path*: an ffmpeg program of this computer, not on a network nor in the models' folder) or *Frames*. **Quality**: *Standard* (small files), *High* (the default: sharp detail in motion,
  ≈ 8 Mbps at 1280×720 and 30 fps) or *Maximum* (≈ 17 Mbps); *Bitrate Mbps* sets the MP4's bitrate directly. The
  inspector shows the bitrate and the expected file size. Each take goes to `Recordings/<scene>_<time>` in the project (`video.mp4`,
  `frames.csv`). Through the Unity MCP: `simulean_record_shot`, `simulean_record_start`, `simulean_record_status`
  (a take in three calls). A Recorder is placed with its component switched off, so playing the scene by hand neither
  drives the clock to *Start At* nor records; a take started from the MCP switches it on for that take. Tick the
  component to record by hand.

Both are views: the results are the same with or without them.

## Floor Zone and decoration

SimuLean window ▸ *Settings ▸ Run-time views ▸ Floor Zone* (or *Healthcare ▸ Visuals ▸ Floor Zone*): a coloured
area on the floor with its name — a waiting area, a unit, a corridor — read from above. Set *Size* (m), *Color* and
*Label*. The other *Decor* presets place library models with no element (Hospital Bed, Stretcher, Wheelchair, Side
Table); through the Unity MCP, `simulean_place_model` places any library model (`HospitalBed`,
`WaitingChairs/Seat_Table`, an asset path) under a *Decor* group. Decoration never changes the results.

## Showcase view (demos and videos)

View-only pieces for a scene that is shown rather than studied; none of them changes the results.

- **Showcase Look** (*Run-time views ▸ Showcase Look*): post-processing (tonemapping, bloom, contrast, vignette),
  anti-aliasing and ambient occlusion on every camera while it is on — captures and recordings too —, a soft ambient
  light, a reflection probe over the floor and an outside ground. Everything it builds is rebuilt on enable and never
  saved; switch *Ambient Occlusion* off for a lighter render.
- **Concrete floor**: the floor's *Surface* = *Concrete* (saw-cut joints every *Grid Cell* m) and *Concrete Tint*.
- **Painted floor zones with a sign**: a Floor Zone's *Style* = *Painted* (only a line round the area) and *Caption* =
  *Sign* (the name on a panel hung at *Sign Height*).
- **Item carriers**: an element's *Item Carrier* (a skid, a skillet, a hanger, a pallet) rides under — or holds from
  above — every item that enters it, and stays with the item until another element mounts another or takes it off.
- **Station model parts**: *Visual ▸ More of the look ▸ Hidden parts* of an element switches named parts of its 3D model off (a tunnel's glazing).
- **Many stored loads**: a Storage System's *Instance Stored Loads* draws the loads resting in its lanes GPU-instanced —
  a few draws per mesh, material and colour instead of one renderer per load — for storages of thousands of totes. Same
  model, colour, place and LOD; a load draws itself again while it moves (a shuttle or crane lifting it) and rests
  instanced once its lane is laid out again; a click on a stored load still selects it. Off by default. Only mesh
  renderers are instanced (a label's text keeps drawing itself), and a load's LOD follows the main camera.

## Transport network on the floor (markings, congestion heat map, loads on robots)

View-only pieces for vehicles on a transport network; none of them changes the results.

- **Network Floor Markings** (*Run-time views ▸ Network Floor Markings*): the network painted on the floor, in a run as
  in the editor — a small code sticker on every node (*Node Size*, default 0.10 m), a chevron on every one-way track
  pointing the way it is driven (*Chevron Size*, *Chevron Spacing*: 0 = one per track; *Two Way Chevrons* for a pair
  on two-way tracks) and, with *Lane Tint* = *By Track Type*, *By Capacity* or *By Profile* (the classes of road), a tinted strip under each track. *Node
  Filter* / *Track Filter* choose the nodes and tracks by id (`*` any text, `?` one character, `|` alternatives; a
  track is drawn when both its nodes match), *Track Types* the kinds of track. Hundreds of nodes stay three renderers;
  nothing is saved in the scene (rebuilt on load) and nothing runs per frame. After moving nodes, *Rebuild*.
- **Congestion Heat Map** (*Run-time views ▸ Congestion Heat Map*): in a run with a team under traffic control, each
  track coloured from green (free) to red (congested) by the *Statistic* — mean occupancy over the track's capacity,
  waits, time waited, or the vehicles on it now — with a legend bottom left. Off at the start unless *Visible At
  Start*; key **T** shows / hides it; recoloured every *Interval* s (default 1). *Scale Max* fixes the value painted
  red (0 = the busiest tracks of the moment: for the occupancies the 95th percentile of the occupied tracks, at least
  5 %, so a robot grid whose tracks are each busy a few % of the time still shows its hot spots; the largest value
  otherwise); the legend's red end shows the value (e.g. 18 %). The same numbers are the run's `segments` table.
- **Vehicle Ways** (*Run-time views ▸ Vehicle Ways*): in a run with a team under traffic control, the way each vehicle has
  ahead, from the track it is on to where it goes, in its own colour and with chevrons the way it drives; ways that share a
  track lie side by side. It is the way it has now: the shortest, one round a closed crossing, or the one a team's planner
  chose. Off at the start unless *Visible At Start*; key **Y** shows / hides it; *Vehicle Filter* keeps some (`AGV 0*`).
- **Footfall Map** (*Run-time views ▸ Footfall Map*): in a run whose people walk on a walk grid — a team whose travel
  is *Grid*, or items that walk by themselves on it —, the grid's floor coloured from green to red by how much it is
  walked: the *Statistic* is the passes (walks that crossed each cell) or the mean occupancy (walkers in it on
  average), for everybody or one *Walker* (a team's name, or an element whose items walk; `team:Name` / `items:Name`
  when a team and an element share a name). Off at the start unless
  *Visible At Start*; key **G** shows / hides it; repainted every *Interval* s. *Scale Max* fixes the value painted red
  (0 = the 95th percentile of the walked cells). Cells are about 1 m (*Footfall Cell Size* on the Walk Grid). Only walks
  that take model time count, each when it ends. The same numbers are the run's `footfall` table (the *Footfall* sheet
  of an export).
- **A load that keeps its heading**: on a resource team (its *Visualization* section), *Load Keeps Heading* makes a carried load
  keep the heading it stood with when it was lifted, while the vehicle turns under it — a robot under a shelf pod. It turns only at a station that presents
  a face (a Picking Station's face turn, over that turn's time). Off by default (the load turns with the vehicle). With the team's *Turn Time* (traffic control) the vehicles rotate on the
  spot over that time instead of snapping.
- **A load's carry socket**: a load model with a child named `CarrySocket` (e.g. a shelf pod's frame, above its feet)
  rests that point on the vehicle's `LoadSocket`; other loads rest their bottom there, as before.
