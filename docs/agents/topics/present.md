# Topic: presenting a model — layout, dressing, camera views, pictures and a video

Read after the core ([workflow.md](../workflow.md)) **only when the task asks for it**: the model is built and checked,
and the brief wants camera views of the scene, a picture or a demo video. Building, running or changing a model never
needs this module.

The rule of this stage: **decide from text, not from pictures.** Every command here answers what is wrong with a view
(a target out of the frame, hidden behind something, a camera under the floor) before anything is rendered. A picture is
the stage's output for the person who asked, not your way of checking it: render one at the end, small, and read it
only if you must. Never `eval`, nor the editor's generic transform or game-view tools, on the camera or the scene:
everything here is a command.

## Reading the layout (`simulean_model section=layout`)

Before any view, read where things stand — one call, as text:

- `simulean_model section=layout` answers a summary line (counts per kind, the model's extent, the floor, the
  building, the problems' count) and `problems`, errors first, one sentence each naming the objects: footprints that
  overlap (with the overlap in m), objects floating or off the floor, outside the building, a flow step running
  against +X (the flow runs along +X, the fronts face −Z; a loop back is not counted), a flow line crossing another
  element, decoration inside an element, a wall or column of the building standing in an element, gaps narrower than
  an aisle between elements the flow does not link. That is
  all by default: decide from it.
- The rows when you need them: `fields=at,footprint` (`fields=all` every field), `objects='A;B'` (names or paths;
  `objects=network` the transport nodes; a wall or a column of the building too — a wall's place is its start, and
  `runs` says to where) or `detail=full`. One row per object: `type`, `at` [x, z], `rotY` and `y` when not 0,
  `footprint` [length along the object's own X, depth along its own Z, height] (m, to the cm — turned with it by
  `rotY`), `model` (its 3D model), `stage` (its place along the flow, 0 = a start); teams with `members` and `home`, a
  storage with its `lanes` and `laneEnds`; the transport nodes in short; the decoration only with `detail=full` or by
  name.
- `problems=only` gives every problem (the default lists the first 30); `aisle=3` for forklift aisles (default 1 m,
  `0` = no gap check); `detail=full` each problem's `kind` and `severity`, every node, every lane's place.
- Fix with `simulean_move` (it answers the overlaps it leaves; `rotY=` turns the object, in place or as it moves) and read
  the layout again. The checks use boxes: a team
  member at its station shows as an overlap (a warning); cranes are not compared (they reach over what they serve).
  Outside Play only: stop Play before reading the layout.

## Arranging the layout (`simulean_move action=arrange`, `near=`)

Lay the model out by parameters, never object by object with coordinates you work out yourself:

1. **Read** `simulean_model section=layout` (its problems).
2. **Preview** `simulean_move action=arrange preview=true`: how many objects it would move, one row each
   (`name: x, z → x, z`; the first 20, `detail=full` all) and the problems it would leave; the scene is not touched.
   The flow runs along +X by stage (the longest way from a start), parallel branches in rows along Z, footprints
   `aisle` m apart (default 1; `aisle=3` with forklifts or AGVs); the teams stand on the open side of the stations they
   serve (in front, −Z; behind a U's return leg), the lists, downtimes and reactions in a row behind (+Z), a transport
   node moves with the elements whose location it is.
3. **Arrange** with the same arguments without `preview` (one undo step). Options: `style=line|u|grid` (`u` folds the
   line back behind itself after half its stages; `grid` wraps the stages into bands behind), `origin='x,z'` (where
   the line starts; default where its main row starts now, so arranging again moves nothing), `objects='A;B'` (only a
   part: objects or groups; the rest stays and is kept clear of), `keep='A;B'` (left where they are — elements, teams,
   tools, nodes; the rest goes around them), `rotate=true` (turn each element so the flow runs along its own +X;
   default: turns kept).
4. **Read what is left**: the answer's `problems` (the same sentences as `section=layout`), `notes` (what kept its
   place and why: signs and floor zones, a node shared with an element that stayed, the network to re-lay, decoration
   now inside an element) and `warnings` ("travel distances changed": a study's results change with the layout;
   re-run it). A `u` or `grid` whose problems show crossing flows: arrange as a `line`, or arrange its parts one by one.
5. **Details by relative placement**, not coordinates: `simulean_move object=Crew near=Press side=front`
   (sides in the near object's own frame: front = its −Z, back = +Z, upstream = left = −X, downstream = right = +X;
   `gap` m clear — default 1 m, an aisle, for objects and decoration alike; `gap=0` touches; `align=center`,
   `upstream` / `downstream` in front or behind, `front` / `back` beside an end). Several at once in one
   `simulean_apply`: `{"op": "move", "object": "N3", "near": "Press", "side": "front"}` (a network to re-lay, say).
   Decoration the same way: `simulean_place_model asset=… near=Desk side=back gap=0.3`, and a row of copies with
   `count=4` (and `step=` m between centres; default side by side) — chairs along a desk, rails along a conveyor; one
   call and one undo step for the whole row (the answer gives the count and the first 20 copies). A kit's segment
   tiles at its pitch, not its box: `SafetyFence/Fence_Panel` is 1.00 m post to post but its box is 1.03 m (its post's
   foot plate and the clamps round the next post), so a fence run is `count=6 step=1 along=z` (or the *Safety Fence*
   preset); the default step, the box size, leaves 3 cm gaps.
6. **A model's real size before placing it:** `simulean_place_model action=check asset=AGV` (or `object=<placed>`)
   answers, as text, its size (length along its X × width along its Z × height, as placed unturned), where its pivot
   sits against that box, triangles and renderers per LOD with the LODGroup's heights, each material's shader and
   which maps are assigned, and its sockets (child transforms such as `LoadSocket`) with their offsets from the pivot.
7. **A model not imported yet:** a placeholder box of its size, `simulean_place_model asset=Box name=ShelfPod
   box=1.2,1.2,2.2 colour=#E8C547 x=… z=… rotY=…` (L along its X, W along its Z, H; its pivot at its bottom centre:
   decoration, never part of the model). When the model arrives, `simulean_place_model asset=ShelfPod instead=ShelfPod`
   puts it in the place of every placed object of that name (`Name#n` one of them), each keeping its position, turn
   about the vertical, parent and name — one undo step.
8. **Items jumping between distant elements** (a transfer conveyor between two stations): put a Delay between them
   (its delay = the transfer time; the *Transfer Conveyor* preset). Bodies on skids between stations: *Skid Conveyor* lanes (a Length-Limited Lane with a speed: its items move
   straight along its own X) and a *Skid Turntable* at each corner (Automotive pack); a ride-in onto a moving lane
   (Move Item to `MySlot`) follows the body's place on it and ends on it.
9. **A Delay drawn as a conveyor** (view only: the same element, settings and results; never a study
   factor). `simulean_add_element type=Delay itemView=Conveyor` (or `simulean_set object=<delay> key=itemView
   value=Conveyor` on a placed one): its items travel one behind the other, in the order they came, along a path through
   its own model — the entry (`Way_In`), the `Path_n` points of its kit pieces **in the order the pieces are placed
   under it** (a kit's chain from entry to exit), then `conveyor.waypoints[i]` (local `x,y,z`), the exit (`Way_Out`) —
   each as far as its stay, `separation` apart (0 = its length), queuing at a blocked exit and catching up when it
   frees. A piece with a `Table` part (`conveyor.tablePart`) is a turntable: the table meets the item aligned with the
   incoming leg, item and table turn, the item rolls off, the table returns (`conveyor.turnLength` m of travel per
   turn, 0 = the item's length); the next item waits off the table. `conveyor.reverse = true` runs the path from its
   last point to its first with the items facing the way it was drawn: they back in (a truck reversing into its lane —
   draw the path the way it drives out). `conveyor.backFrom = n` makes path point n (0 = the entry; waypoint i is point
   i + 1 when there are no kit pieces) a reversing point: forward up to it, then backing along the rest facing the way
   they came (a truck driving past its lane and backing in).
   - *Riding platforms*: a Queue riding on a crane (`ridesOn`) draws its items on the crane model's sockets with
     `rideSockets` (one name per entry, `key=rideSockets[0] value=BackreachSlot_1` …: `_1.._3` for one platform,
     `_4.._6` for the other); they follow the crane's view. `rideHandOver` = `SetDown` (the AGVs' drop buffer: the box
     rises from the AGV's deck to its socket over the unload time) / `PickUp` (the buffer AGVs take from: it comes down
     to the deck) / `Both` draws the hand-over as the crane's lift; `rideLifter` = a part of the crane's model that lifts
     the box (`PortalTrolley` on the library `StsCrane`: it travels over the deck, lowers its spreader, carries the box
     over the platform's other boxes and is hoisted clear); view only. A crane setting a box down on its own platform
     lowers it onto the free socket.
   - *Dip tank*: the Automotive *Dip Tank* (entry, modules, exit pieces with their `Path_n`: the dive and climb) —
     `simulean_set object="Dip Tank" key=itemView value=Conveyor`; `separation` stays the skid gap.
   - *Curing oven with a U-turn*: kit pieces in chain order under the Delay — entry row, two `CuringOven/Oven_Turn`
     chambers (the second 6.2 m along the first one's +X, turned 90°), exit row — then `itemView=Conveyor`: the bodies
     turn on the two tables.
   Reactions still add per-item cues on top (a roof, a colour).
   - *Containers that count their content in labels* (a stock tote's `stock_<sku>` units, no sub-items): a Set Item Look
     with `actions[i].fillLabel=stock_*` (a label, or a prefix ending in `*`, added up) and `actions[i].fillCapacity`
     (absent = the item's `capacity` label) draws a fill level inside the item that follows the labels — a decant fills
     it, picks empty it. Off unless set; view only. Fire it on a signal every such container passes (leaving the
     storage, entering the loop).
10. **A Resequencing Bank drawn as conveyor lanes** (the same kind of derived view: drawing only, never extracted, never
   a study factor): `simulean_set object=<bank> key=laneView value=Conveyor` (and `laneSpeed`, metres per time unit) —
   an item rolls to its lane place, never nearer than a pitch to the one ahead, and comes in square to the lanes (along
   them to a transfer behind the tail, across, in). The Automotive `Colour Bank` preset is one; a body leaving a lane
   for the next station rides out square with Move Item `motion=Square` (next section).

Every one of these answers the problems naming what it moved: fix them before setting the views.

## Dressing the scene (`simulean_place_model action=dress`)

The order of the stage is **read → arrange → dress → views → shots**: dress once the layout is right, then set the views
on the dressed scene. One call dresses the scene round the model by kits, from parameters — never place a floor, walls,
chairs or rails one by one:

1. **Preview** `simulean_place_model action=dress preview=true`: one line per kit of what it would make, and the
   planned decoration that would stand in an element. Nothing changes.
2. **Dress** with the same arguments without `preview` (one undo step). `kits=` picks what (default
   `floor,cranes,markings,decor`; `all`):
   - `floor` — the scene's floor fitted to the model (to the hall with `building`) plus `margin` m (default 3);
   - `building` — an industrial hall round the model, `margin` m to its walls (at least 1.5), a door in the wall nearest
     each source and exit, columns along the walls (none inside), `height=` m (default 8.18, higher over a crane). Ask
     for it when the brief wants a building: its walls hide the model from views outside it, so frame the views from
     above the walls or inside the hall. A hall of a given size instead: `hall=60,40 origin=-10,-20` (inside size X,Z
     and its south-west inside corner; rounded up to the kit's 2 m cells), and the doors listed instead of one per
     source and exit: `doors=west:15.3:dock;west:21.3:dock;east:-9:personnel` (wall, the door's centre along it — world Z
     on west / east, X on south / north —, type dock / sectional 4 m or personnel 2 m; `none` = no door). Doors snap
     to the walls' 2 m cells and keep a cell apart: dock doors are **6 m apart at the closest** (a design with doors at
     3.7 m cannot be built with the kit — space them 6 m, or leave some out). A wall or
     column standing in an element is a problem of the dressing and of `section=layout` alike, in the same words;
   - `cranes` — columns under an overhead crane's runways when nothing carries them (a crane on its own columns or on
     its legs is only said);
   - `markings` — a coloured area zone per group of the hierarchy (else per flow stage) and the walkway in front of the
     model (two floor-tape lines);
   - `decor` — the library packs' decoration by role, each pack's for the elements of that sector (by their model, the
     people of their team or the items they receive, else the scene's main sector): aisle rails along a rack's face
     (any scene), a supply pallet behind each manual station of a manufacturing scene (a station whose team is
     people), a row of waiting seats behind a queue of patients that has no seats. A nurse's room gets no pallet;
   - `lighting` — a sun, when the scene has none.
3. **Read what is left**: `dressed` (made / removed / kept), `kits` (a line each: sizes, doors, what each role got),
   `problems` (only those the dressing leaves: decoration in an element or in other decoration, a wall or column of the
   dressing standing in an element or a prop, an object outside the hall or off the floor, a crane runway with nothing
   under it) and `notes`. Long lists (doors, cranes) name the first few; `detail=full` lists every object made.
4. **After a change** (`simulean_move action=arrange`, a moved station): dress again with the same `kits`. It keeps what
   is already as planned and rebuilds only what moved; twice in a row it changes nothing. `objects='A;B'` dresses a
   part (its markings and decoration only).
5. **Undo it** with `clear=true` (`kits=` to clear only some): it removes only what dressing made, never an object you
   placed with `simulean_place_model asset=…` (one you put under a generated object is moved to the scene root and
   named in `notes`), and puts the floor back to its size. A `kits=floor` call after a hall was dressed keeps the floor
   under the hall.

The dressing is decoration: a run is the same with or without it. Refused in Play.

**A showcase** (a demo, a video) goes further, all view only:
- the **Showcase Look** tool (`simulean_add_element type=ShowcaseLook`): post-processing, anti-aliasing, ambient
  occlusion, ambient light, reflections and an outside ground; every camera that renders while it is on, captures and videos included, gets it;
- the floor as a plant's: `simulean_set object=Floor key=surface value=Concrete` (joints every `gridCell` m);
- floor zones painted and signed: `style=Painted` (only a painted line round the area) and `caption=Sign` (the name on a
  sign hanging over it, `signHeight`);
- what the items ride on: `simulean_set object=<element> key=itemCarrier value=<library model>` (a skid, a skillet, a
  hanger) — every item that enters gets it under its visual and keeps it until an element mounts another or takes it
  off (`itemCarrierAction=TakeOff`); a hanger's `HangSocket` holds the item from above;
- **pushed carriers** (a bed, a stretcher, a wheelchair: a model with a `DriverSocket`): a person carrying an item on one
  pushes it from the `DriverSocket`, foot end first; `simulean_set object=<element> key=carrierLead value=Head` makes the
  moves **into** that element go head first with the person at the foot end (a bay whose head-wall is ahead). A team
  held with its item (`processBy.release=AtElement`: an ambulance crew) is drawn pushing the item's carrier wherever it
  waits, and walks it back empty when the item is put on another carrier (`itemCarrier=` of the bay's own trolley);
- **parked carriers**: `itemCarrierAction=Park` on a room (a CT, a theatre) leaves the entering item's carrier at the
  room model's `Place_Carrier_0` (or `Place_Carrier_1`; `parkAt=<socket>` to choose), `exitPark=<scene object>` rolls it
  away while the case runs, and `transferAt=Place_Carrier_2` + `remountAt=Place_Carrier_3` bring it back when the item
  is done: the patient slides across at the transfer place, then waits on it at the remount socket (without them it is
  mounted again as the item leaves); a bay model's own parked `Trolley` is hidden on its own while a patient that
  brought a carrier stands on its slot. `simulean_validate` names a socket that is not there and park settings without `Park` as errors;
- **how a patient moves — one label, `mobility`** = `Walk` | `Wheelchair` | `Bed` | `Stretcher`: set it where the
  patients are created (`simulean_set object=<source> key=createLabels value="mobility = pick(6, 'Walk', 2,
  'Wheelchair', 2, 'Bed')"`) or change it on the way with a reaction's Set Label (triage puts a patient on a bed); the
  view mounts the pack's wheelchair, bed or stretcher, lays or seats the patient on it and the member moving it pushes
  it. Don't give elements an Item Carrier to put people on beds: the label decides (keep Park / Take Off for rooms
  with a table). View only: no result changes.
- **people at their places, by connection alone** (the service rule): a Multi-Server, Queue, Delay or Agenda whose
  model — or a model placed under it, or listed in `placeModels` (`simulean_set object=<element> key=placeModels
  value=<bay 1>,<bay 2>`) — has occupant places draws each item at the first free one, kept until it leaves: seated on
  a chair row, lying on a couch or table, a part on a bench — drawn there at once: the views move people only over model
  time (a travel, a walk link), and a move in no time is a snap unless `animatePlaceMoves` is set on the person's view;
  those beyond the places stand spaced in front of the element. Staff members take its staff places, one each (seated
  at a desk). Nothing to set — no layout, no item position; an element with no place keeps its layout;
- **items in their own bay**: an element with `slotLabel` and `workNodes` (a bay per work node; its library model —
  `EdTreatmentBay`, `PreOpBay`, `PacuBay` — within 2 m of the node) draws each item whose label names
  a node in that bay: its carrier on the bay's `Place_Carrier_0` (or `Place_Carrier_1`), head to the head-wall, an item without
  a carrier on a `Place_Occupant_Lie_0`, else on the node; the label may also name a bay model or place by name, or a
  place by its number; nothing else to set (resources topic: `slotLabel`);
- **lying patients**: a person on a bed or stretcher (`itemCarrier=HospitalBed` / `Stretcher` / …) lies on it, head to
  its head end; a person on a room's `Place_Occupant_Lie_0` lies along the place's Z, head to +Z, and a person at any
  place looks along its −Z (the places convention: nothing to set; a model of your own turns a place node to make it
  look elsewhere); a theatre's drape shows only while a patient is on the table;
- a paced line's view **sections** (`sections[i].fromPosition`, `.itemCarrier`, `.setHeight`, `.vehicleHeight`): trim
  on skillets, the chassis section on raised hangers, the final section back on skillets — one line element;
- part of a station's model hidden: `simulean_set object=<element> key=hiddenParts value=["Roof","Glazing"]` (names of
  parts of the chosen model, at any depth — a booth's or tunnel's roof and panes so the item inside shows from the
  camera above, a fixture the line already brings; kept when it is rebuilt; a part goes with all its levels of detail;
  a name that picks nothing warns with the model's parts);
- an element that is only data (no model on the floor): `simulean_set object=<element> key=look value=None` — its own
  renderers and its stand-in go at once (`hiddenParts` hides nothing of a stand-in); `look=Virtual`: a marker on the floor;
- a look is a view, with one exception: a Straight or Grid team walks to where a person stands at the station, and that place is
  the look's (its staff point). Give the looks before the runs you report, or give the station a location node, which fixes the
  place;
- the items ride on the `LoadSocket` of the model shown at that moment: a reaction that changes an item's look
  (`SetItemModel`) needs the socket in the new model too, and what a Combiner joined before keeps its first place;
- a load that a station holds while its vehicle waits (a Multi-Server with `transportBy`) is drawn at the station's
  `inItemPosition`, not on the vehicle: put that point at the height of the vehicle's deck;
- part of a placed model (decoration, kit pieces) hidden the same way: `simulean_place_model asset=<model> …
  hiddenParts=Roof,Glazing`, or later `simulean_set object=<placed object> key=hiddenParts value=["Roof"]` (kept in the
  scene; `value=""` shows them again) — also a piece placed under a station (a dip tank's modules under its element):
  the station's own `hiddenParts` hides parts of its chosen model only, so set each piece's list;
- a resequencing bank's lanes on a store's compartments: `slotsRoot=<the store>` (its `Slot…` sockets, lane by lane);
- rows of kit pieces (conveyor, oven, tank modules: they tile along their own Z) with `count= step= along=z`;
- a transport network painted on the floor: `simulean_add_element type="Network Floor Markings"` — a code sticker per
  node (`nodeSize`, default 0.10), a chevron per one-way track (`chevronSize`, `chevronSpacing`, `twoWayChevrons`),
  lanes tinted with `laneTint=ByTrackType|ByCapacity`; `nodeFilter` / `trackFilter` (id patterns `*` `?` `|`) and
  `trackTypes` choose what is drawn. `simulean_set` rebuilds it, and so does a `simulean_set` on its network; after
  moving nodes, `simulean_invoke object=<it> action=Rebuild`;
- the traffic on that network as a heat map in a run: `simulean_add_element type="Congestion Heat Map"`, then
  `simulean_set key=visibleAtStart value=true` for a take (off by default; key T in Play) and `key=statistic`
  (`Occupancy`, `Waits`, `WaitTime`, `CurrentOccupancy`); tracks green → red, red at the busiest tracks of the moment
  (the legend's red end gives that value; `key=scaleMax` fixes it), a legend bottom left;
- the way each vehicle on that network has ahead: `simulean_add_element type="Vehicle Ways"`, then `simulean_set
  key=visibleAtStart value=true`, or `views='Vehicle Ways'` for one picture (off by default; key Y in Play);
  `key=vehicleFilter` keeps some of them (`*` `?` `|`);
- where people walk as a heat map in a run (a model with a walk grid: a team whose travel is `Grid`, or items that walk
  on it): `simulean_add_element type="Footfall Map"`, then for a picture `simulean_capture at=<time> views='Footfall Map'`
  (shown for that picture only; a shot's `views=` for a take), or `simulean_set key=visibleAtStart value=true` to have
  it on from the start (off by default; key G or the HUD's *Customize* menu in Play); `key=statistic` (`Passes`,
  `Occupancy`) and `key=walker` (a team's name, or an element whose items walk; `team:Name` / `items:Name` when both
  share a name; empty = everybody); the floor green → red, red at the busiest cells (the
  legend's red end gives that value; `key=scaleMax` fixes it). The cells are about 1 m (`footfallCellSize` on the Walk
  Grid);
- robots under shelf pods: `simulean_set object=<team> key=loadKeepsHeading value=true` — a pod keeps the heading it
  stood with when lifted, while the robot turns under it and where it is set down (not its cell's), and turns only at
  a Picking Station's face-turn step: in place on its robot, over that step's time, ending with the asked face (1-based,
  of the station's `faces`; face 1 = the pod's front, the next clockwise from above) towards the operator. With the
  team's `turnTime` the robots rotate on the spot over that time. Starting headings: turn the storage's cell anchors
  and set `laneHeading = true` on the storage (the `Pod Storage Field` preset does); a pod stands with its cell's
  heading until lifted. A load model with a `CarrySocket` child rests that point on the robot's `LoadSocket`.
- a milk run's train: a spatial team's members draw it; an abstract team's needs `key=tractorPrefab` (a tugger) — with
  neither, nothing is drawn and the run warns.
- a lift, or any vehicle that is a part of a placed model: the member moves that part, `simulean_set object=<team>
  key=members[0].view value=<the object>` (e.g. the model's `Carriage`); the model stands where the home node is. Loads of a round ride each on
  its own place if the model has them (`Place_1`, `Place_2`), else on one another.
- a vehicle walked by a person (a pallet truck whose child has an Operator Appearance): its vehicle animator's *Walker*
  `Pulls` puts the person ahead of the leading end (`Pushes`: behind the trailing end), facing the motion, whenever it
  drives its other end first on a two-way track; `None` (default) leaves it as built. The library's
  `PalletTruckOperator` member prefab pulls already: use it as the team's member model;
- a person who pushes his load (the library's cage pusher): a member model with a `PushSocket` child stands the load
  on the floor in front of him, its open side leading, instead of carrying it lifted; nothing to set;
- an element that is not on the floor (a data-only queue, a list's holder) with an Element Label `showText=false`:
  its items are hidden and no text is drawn.

**The congested tracks as text** (no picture needed): the run's `segments` table. Keep the set,
`simulean_results action=save` (answers its id), then `simulean_query sql="SELECT node_from, node_to, waits,
wait_total, occupancy_avg FROM rs_segments WHERE set_id = <id> ORDER BY wait_total DESC LIMIT 10"` (or `ORDER BY
occupancy_avg DESC`); delete the stored set afterwards (`simulean_results action=delete resultSet=<id>`).

**The most walked areas as text**: the run's `footfall` table (a row per walk grid, walker and footfall cell walked:
`passes`, `occupancy_avg` = the mean number of walkers in the cell). A study keeps it with its runs' detail — give the
run `timeline=` —; then as above, `simulean_query sql="SELECT walker, center_x, center_z, passes, occupancy_avg FROM
rs_footfall WHERE set_id = <id> ORDER BY passes DESC LIMIT 10"`. Only walks with model time count (a team's travel legs,
items on foot), each when it ends.

## Camera views (`simulean_view`)

The scene camera's views — keys 1–9 in Play, and the reset view (key R) — one call per view:

- `simulean_view view=Overview` frames the whole model; `simulean_view view=Press objects=Press elevation=60 azimuth=90`
  frames named objects (`'A;B'`) from an angle, exactly as `simulean_capture` frames them.
- `index=0..8` puts the view on key 1–9; `initial=true` makes it the reset view; `apply=main` moves the main camera
  there now; `remove=true` deletes it; no `view` lists them (one row per view, the reset view first). The reset view
  follows the view it stands at: reframe that view and the reset view moves with it (the answer's `initial` says so).
- A view keeps the objects it frames (`objects=`; a new view without them, or `objects=all`, = the whole model) and is
  checked for them. Changing only `elevation` / `azimuth` / `distance` of an existing view frames those objects again
  at the new angles: give the angles alone, never the objects again. A view whose objects are not known (set by hand
  on the Camera Controller) turns about its own pivot instead, and a note says so: give it `objects=` once.
- Views share the camera's field of view (`fov` changes it for all). Elevation stays in the controller's pitch range
  (5–89°) and the camera at least its minimum height above the ground: the answer's `notes` say when a value was clamped.
- The answer starts with `problems` (or one clean `check` line) and what the view `frames`; `detail=full` adds the pivot,
  the distance and every target of the check.

## Checking a framing without rendering (`simulean_capture check=true`)

`simulean_capture check=true` with `objects=…`, `shot=<name>`, `view=<name>` or `shot=all` renders nothing and answers
per target: in the frame (whole / part / out), the share of the picture it fills, and what hides it; plus camera
problems (below the floor, inside an object, too close). Fix the angle or distance from that text and check again.

- A shot is checked for its target (a fixed shot for the model's elements, where only hidden ones count); a view for
  its own objects. To ask about other objects from that same framing, add them: `shot=Overview objects=all check=true`
  confirms the overview frames **every** element (each one out of the frame is a problem), `objects='A;B'` only those.
- `objects=all` without a shot or view frames the whole model and checks each element as a target.
- A fitted framing (no `distance=`) whose camera would stand in a wall or a machine, or outside the hall with a wall
  hiding the objects, is taken from higher up (15° steps) or wider (fov 55°, 70°) instead, the nearest change that
  shows them; the answer's `reframed` says what was in the way and the angle taken. A framing that works is kept as it
  is; give `distance=` to keep a pose exactly as asked.

The check works on bounding boxes: it is coarse for large hollow meshes (a hall, a rack) and does not count a box that
contains the camera or the point it looks at as hiding it.

## The runtime HUD (`simulean_hud`)

Every scene has a runtime HUD (set up with the clock). Set it up for the model in one call, then check what it shows:
- `simulean_hud` alone answers its preset, model kind, panels, pins, theme, state dots, the bottleneck mark, the clock's KPI
  display records and the **problems** (a pin or a record that names what the model does not have). Fix every problem.
- `kind=` lays the panels out for the model: `Manufacturing` (stations in a flow: flow and the likely bottleneck first),
  `Logistics` (vehicles, operators, routes: the fleet first, no bottleneck mark), `Service` (clients waiting: queues and
  waits first), `Basic` (KPI tiles, legend, the selection). `Auto` (the default) reads it from the model in Play.
- `display=` gives the KPI tiles their label, unit, format and target, one record per KPI or metric path:
  `display="jobs_per_hour: label=\"Jobs per hour\" unit=/h format=N1 target=55 warn=50;oee: label=OEE format=P1 target=0.85 warn=0.75"`.
  Without records the tiles are the model's KPIs, and without KPIs output, output per hour, WIP and time in system.
- `pins=` chooses the KPI strip's tiles, in that order (`pins="oee;jobs_per_hour"`; the user does the same in Play from the strip's last tile); `element:Name` keeps an element in the panels.
- `preset=Presentation` is a video's HUD (tiles, legend, the shot's title band, the clock, the icon); a take shows it
  by itself, and each shot can change it (below).
- `panels="charts=off;teams=on"`, `theme=Light`, `badges=All`, `bottleneck=Off` adjust the rest.
- **See and drive it in Play** — pause the run at a moment (`simulean_capture at=… check=true exitPlay=false`), then
  `simulean_capture screen=true` is the Game view as the user sees it (HUD, badges, overlays; a camera picture has none;
  the height follows the view's proportions, and `gameView` says when it is not the one asked),
  and `simulean_hud_interact` drives it as a user does: `action=select object=Pick_1` (a click: the drawer opens; a team
  member by its object name, `item@Element` for an item inside — a stored load opens its storage first, as a click),
  `action=menu name=views|customize|kpis|run|seed|help`, `action=tab name=kpis|charts|detail` (the drawer's tab),
  `action=workspace name=data`, `action=close`; every answer gives the workspace, the open menu, the selection, the drawer
  and what it shows as text (`drawerShows`: title, state, the tab's rows). `simulean_capture cancel=true` leaves Play.

## Levers and scenarios for the model's user (`simulean_hud levers= scenarios= replications=`)

What the runtime interface lets its user try is kept on the clock; a run never reads it. One call sets it all:
1. **Choose the levers from `simulean_params`**: only keys the user would change (staff, capacities, a rule, the data
   set). One record per lever, separated by `;`: a number `team:Nurses.members: label="Nurses per shift" unit=staff
   min=4 max=12 group=Staff` (a whole number moves by 1 unless `step=` says otherwise), a choice `Triage.routing.rule:
   options=Fifo|FastTrack` (a catalog choice or yes / no needs no options), a data set `data:Arrivals.from:
   options="Arrivals|Arrivals Winter"` (other tables of the model with the columns the readers need), a table the user may
   replace `data:Arrivals: load=true`. Quote a value with spaces.
2. **Write the scenarios as the study's scenario JSON** plus `title`, a one-line `description` (≤ 140 characters) and at
   most one `"base": true` (none = the model as built): `scenarios='[{"name": "today", "title": "Today", "base": true},
   {"name": "winter", "title": "Winter peak", "description": "30 % more evening arrivals", "data:Arrivals.from":
   "Arrivals Winter"}]'`. A scenario sets only what differs; the rest is the model's value. Every value inside its
   lever's range or options.
3. `replications=10` (the default; 2 to 100) — what a comparison starts with.
4. **Read the answer's `experiment`**: each lever's kind, base value, range or options and `errors` / `warnings`, each
   scenario's values and problems, `comparison` (scenarios, runs, the metrics: the KPI display records shown, else the
   model's KPIs — give display records first). Fix every error; then `simulean_validate` builds the model with each
   scenario. `append=true` adds records (a lever of the same path, a scenario of the same name is replaced); `-` clears.

## A video (`simulean_record_shot`, `simulean_record_start`)

1. **Start from a tour:** `simulean_record_shot auto=tour seconds=30` (optionally `focus=<element>` to orbit,
   `objects='A;B'` for a part) writes the whole shot list in one call — an overview, the model's areas in the order of
   the material flow (a feeder shown where it feeds; returns and empties with the area nearest them, never leading
   one), an orbit of the focus (by default the element with the most connections; the answer says why), back to the
   overview, with glides and captions (each area named by its main element, or its role when it holds several alike:
   `Picking Station: PickA, PickB`). An element whose wiring could not be read is named in the answer's `note`.
   It replaces the Recorder's shots (the answer says how many) and lengthens a glide that would move too fast
   (`smoothed`). With no Recorder in the scene, listing the shots answers an empty list; the tour places one.
2. **Adjust in one call:** `shots=[{"shot":"Area 1","seconds":6,"title":"Cutting"}, …]` — records keyed `shot`, with
   the fields of one shot (`framing`, `object`, `objects`, `distance`, `elevation`, `azimuth`, `orbit`, `lookHeight`,
   `position`, `rotation`, `pose`, `seconds`, `glide`, `glideSeconds`, `fov`, `title`, `subtitle`, `hud`, `kpis`, `charts`,
   `focus`, `follow`, `views`, `remove`, `index`); a shot is
   changed by name or added; `replace=true` makes the records the whole list, in their order — a record naming a shot
   the list had starts from that shot and changes only the fields it gives (`[{"shot":"Overview"},{"shot":"Area 2"}]`
   keeps both as they were, reordered), a new name is a new shot. `orbit=` (not 0) with an `object` makes an orbit
   shot. `objects='Box 1;Box 2'` (a list in a record) frames several objects in one shot — it looks at their middle
   from the shot's angles, the distance fitted to all of them unless given, and the check reports on each — never frame
   a floor zone or a helper object to get two things in; `objects=all` frames the whole model (an overview shot that
   follows the layout, no list of names). A glide (`glide=true`, the default after the first shot) lasts the **whole
   shot** unless `glideSeconds` is given — the camera never holds still: give `glideSeconds` (1.5–3 s) to arrive and then
   stay. A bad record changes nothing and is named. Never one call per shot.
   A **tracking shot** follows something that only exists in the run: `follow='Robots 3'` (a team member, by its name)
   or `follow='item@Storage'` (the first item inside that element when the shot comes, then that item through the
   model until it leaves; the camera then holds), seen from `distance` / `elevation` / `azimuth` (a world direction:
   a steady chase, no swinging), `lookHeight` above it; `object=` is its stand-in, framed before the member or item
   exists and by the shot check (the member's home node, the element). The check cannot see the run: watch the
   tracking shot's speed in the video (a robot at 1.5 m/s is calm at 6 m; a glide into it from a far shot is not).
   A shot's own **clock speed**: `clockSpeed=0.5` (model time units per second of video; 0 = the take's speed) — slow
   down for a close-up, speed up an overview; the next shot without one goes back to the take's speed.
   An optional view for **one shot only**: `views='Congestion Heat Map'` (shown) or `views='-Element Label'` (hidden),
   by its Library name or component type, `;` between several — put back as it was when the shot ends; a name no
   component of the scene answers to is refused.
3. **Read the answer:** every edit answers `problems` (they block the take: a target out of the frame or hidden, a
   camera under the floor or inside an object, a caption placeholder that does not resolve, a 0 s shot) and `warnings`
   (half hidden, tiny, too fast: over 30°/s of turn or 0.5 framed distances per second of travel — each speed warning
   names the `seconds` or `glideSeconds` that bring it within the limit). **Clear them in one call with `fit=true`**
   (alone, or with an edit or `shots=`): every glide and orbit too fast is lengthened to the time it needs — within its
   shot when it fits, else the shot grows — and checked again until none is left, because lengthening one changes the
   glides beside it (fixing them one by one comes in rounds); the answer's `fitted` lists each change, before → after,
   and the take grows by those seconds. A glide out to a larger framing
   is measured against the framing it goes to, so a glide out to an overview counts against the overview; a glide in
   keeps its own framing, so a fast arrival at a close shot is flagged. The answer also says the Recorder's `format`
   (Mp4; Ffmpeg, an MP4 made after the take; Frames, JPG frames only: a warning — fix it before the take with the
   `simulean_set` it names) and, after an edit, `captions`: `placeholders ok (n)` or how many do not resolve (each
   one a problem). `check=true` re-checks without changing anything; `detail=full` only when needed.
4. **What the limits imply** (16:9, the Recorder's 45° field): a turn of 30°/s means a 90° orbit needs 3 s after its
   glide and a full 360° one 12 s — in a 30 s tour keep an orbit to 90–120°. A glide eases in and out, its peak about
   1.5 × its mean speed, so crossing D framed distances needs about 3 × D s (a close shot to the next station, 1–2 s;
   to the far end of a line, 3–5 s). A glide out to the overview counts against the overview and is cheap; a glide
   in from the overview to a close shot, or between two close shots far apart, needs the time the warning names.
5. **Captions** take `{time}`, `{shot}`, `{content:E}`, `{input:E}`, `{output:E}` with exact element names.
   `{input:E}` / `{output:E}` count every item since the run's start (since the end of the warm-up when the clock has
   one), not since the take: the Recorder's `startAt` (a model date) is when the first frame is taken, the run before
   it is driven there at full speed, so a take starting at 08:50 shows the morning's count already. `{content:E}` is
   what E holds at that frame.
6. **The shot's HUD:** a take shows the runtime HUD (the Recorder's `hudPreset`, Presentation by default). Per shot:
   `kpis='oee;jobs_per_hour'` puts those tiles first, `charts='jobs_per_hour;Oven.content'` draws their trend bottom
   right (KPI names or metric paths; the clock must record series: `SeriesInterval`; or the charts of the scene's Dashboard by
   name, `charts='BlocksOverTime'`: a Gantt of the run growing beside the picture, which needs the clock's `recordTimeline`), `focus='Weld 1;Weld 2'` rings
   and names the elements the shot is about and dims the rest, `hud=none` films a clean picture (`hud=Minimal` another
   preset). `auto=tour` sets each area's elements as its focus. A name that does not resolve is a **problem** (the take
   is refused); more than 3 charts, or charts without series, a warning. The Recorder's `endCardSeconds` (0 = none)
   closes the take on the SimuLean wordmark, `endCardTitle` and the headline KPIs.
7. **A moving element** (a tugger train, a vehicle): its members are made by the run, so no shot can follow one.
   Frame the stretch of its route instead — an element shot on the stop or depot it serves, or a fixed shot over the
   route, wide enough for the train's length — and find when it is there with `simulean_capture at=<time> check=true
   objects=<team>` or `simulean_model section=view` (its members' places), then time the shot (`startAt` plus the
   shot's `start`) to it.
8. **Record:** `simulean_record_start` (save the scene first) checks the shots again and refuses to enter Play on a
   blocking problem; `force=true` records anyway, on purpose only. Its answer gives the `format` and warns when it
   writes no video (Frames). Then `simulean_record_status wait=50` until `completed` (the MP4's path, its length and
   the ms per frame).

## A look from visual reactions (a turntable, a lift, a booth)

A specialised machine is a base element plus view-only reactions on its signals — never code, never a change of the
element: its logic and statistics stay the base element's. Build it with `simulean_add_element type=Reaction` and
`simulean_set` (the fields: `topics/logic.md`, *Visual actions*):

1. **The signal** says when: `ItemEntered` (the stay is known at a Delay, a Multi-Server, a single-job station, a Paced
   Line), `ProcessStarted` / `ProcessEnded` (the work), `ItemReady` / `ItemBlocked`, `Indexed`, `ItemExited` (a
   carry-out: the item drawn on for a moment after it left).
2. **The actions, in order** (`withPrevious` runs one alongside the one before): move the item to a place of the
   element's model (`Place_Occupant_Stand_0`, `Table`, `Exit`, `MySlot`, `Next.Take`, `via=Path_*`, or `motion=Square`: across the
   element's flow onto the place's line, then along it), turn it, animate a part, attach
   it to the part and detach it, show / hide a part, an effect. Time them by **fractions of the stay** (they scale with
   it), **seconds** or a **speed**, and give one `Rest` the remainder; a chain longer than the stay is compressed.
3. **One part, one item:** a part (a table, a lift) is exclusive — the next item's step on it waits until the chain using
   it is done, and that wait comes out of `Rest`; a part's last step (the table turning back) may run after the item left.
4. **How it ends:** the item stays where the chain left it until it leaves (blocked, it holds there); end at
   `Next.Take` so the next element takes it in where it is, or at `MySlot` to hand it back to the element's own layout.
   An item that leaves before its chain ends is let go where it is drawn.

Example, a single turntable (a Delay with a `Table` node): on `ItemEntered` — `AnimatePart part=Table motion=Rotate
amount=90 durationMode=Fraction duration=0.1`; `MoveItem place=Table durationMode=Fraction duration=0.25
withPrevious=true`; `AttachItem part=Table`; `AnimatePart part=Table motion=Rotate amount=90 durationMode=Fraction
duration=0.15`; `DetachItem part=Table`; `MoveItem place=Exit durationMode=Rest`; `AnimatePart part=Table motion=Rotate
amount=-180 duration=2` (the return, after the item left).

**The ride-in** (opt-in, no element does it by itself): a reaction on the element's `ItemEntered` with one action,
`MoveItem place=MySlot durationMode=Speed duration=1.5` — the item rides from where it was drawn to its place there and
is handed back to the element's layout. Without it an element puts an item at its place at once.

**A stacker crane is a resource, not a reaction**: its moves take model time, so it is a team member
([resources.md](resources.md), *A stacker crane that serves a store*); its view takes and sets down each body at its
compartment. The Automotive `Selectivity Bank` preset comes with it.

**Check it in Play** (`simulean_capture at=… until=… check=true`, next section): a **pose jump** (an element took an item
over 0.25 m from where the chain left it — end the chain at `Next.Take`, or give that element a ride-in; warning), an item
that left **late** for its chain (the model won; shorten the chain or time it by fractions — information), a **part
shared** by two items (warning), a chain **compressed** into its stay (information).

## Checking the views in Play (`simulean_capture at=`, `simulean_model section=view`)

What the run's views show — items on their stations, members on their way, loads on their carriers — is answered as
text too. Never drive the clock through `eval` (`TimeScale`), capture the game view again and again, or read a view's
fields by reflection.

- **At a moment:** `simulean_capture at=3600 check=true` (a model time in **the model's time unit** — seconds, minutes
  or hours as the clock counts; every answer names it as `unit` — or a calendar date `at='2026-03-02 08:00'`) enters Play when the editor is not in it, drives the run to that moment, pauses it and
  answers the view check; without `check=true` it renders the picture there (the same arguments as any capture) and
  puts the view problems after the framing's. The call returns at once: `simulean_capture wait=50` gives the answer
  (`status` starting / approaching / running, then `completed` or `failed`; `paused` while the editor's Pause button
  holds it). Play is left when the job is done if the job entered it; `exitPlay=false` keeps the run paused at that
  moment, `cancel=true` leaves it (also right after the call, before Play is on). A job that enters Play starts the run
  itself, so `at=0` is the run's start, and the scene's Recorders stay off for that Play (no video is written). The
  names in `objects=` are checked before Play. If the run reached the moment later than asked (a long frame, or a run
  already going in Play), the answer's `note` says so: what is answered is at the time reached.
- **Over a span:** `simulean_capture at=600 until=2400 every=60` checks the views every 60 model time units (default
  the span in 20 steps; at most 200 samples) and answers `checked` (samples, from, to) and the problems, one per kind
  and object, each with the moment it was first seen and in how many samples (`detail=full`: kind, severity, objects,
  first time). A problem seen in one sample is a passing moment (an item mid-move); one seen in most is the view's.
  `frames` is the frame rate of Play over the span, as text: frames, average and worst frame time (and fps), the most
  members and items drawn, the Game view's size — the read-out a showcase needs (the run goes at `every` per 0.25 s
  then, so pick a span that moves at the speed of the video). A slow Play start is traced by the console line each
  run logs, `[SimuLean] Start-up of '<scene>' … ms:` (one time per phase and the slowest element types' start; a
  storage's initial stock shows there).
- **People figures:** when the run draws people (patients, staff, operators), the moment and the span also answer
  `people` — `totals` and `byObject` (per element for items, per team for members; `detail=full` every one), each figure
  summed over the samples: `inObstacle` (in a blocked walk-grid cell, else in a wall), `piles` (at rest closer than
  0.4 m), `stacked` (an item on another item, not its container, with no carrier: any item, not only people), `offPlace` / `overflow` (at rest in
  an element with seats or sockets but away from them, and the people beyond them), `poseMismatch` (should lie and
  drawn otherwise, or seated with no seat), `jumps` (over a span: a drawn move past 40 m, or over 1 m faster than
  2.5 m per model second — `seen` gives the model seconds a frame, so a smaller `every` measures walks) and `standIn`
  (items at an element drawn as a generic workstation), `lyingUnsupported` (lying with nothing under it),
  `headReversed` (lying against its place's head end), `inFurniture` (standing, or in a wheelchair, well inside furniture, away from every
  place), `floating` (not lying, more than 0.25 m above the floor with no place under it) and `carriersOverlap` (two
  carriers on one spot); `verdict` is `pass` or `fail:` with each figure over its limit per sample (a showcase meets
  them; `stacked` and `overflow` have none), `incomplete:` when a label hides people (they are not checked: show them) or a team with `travel = Abstract` works away from its stations (place it there or give it `Straight`), and `nothing checked:` when nobody is drawn. Fix people views by these numbers and keep captures for the
  final review; compare figures only for the same window and step.
- **Vehicles through each other:** without traffic control (`traffic = true`) nothing keeps vehicles apart, neither in the picture nor in the times. The check
  notes vehicles drawn one inside the other, on the way or parked on one point (give them parking nodes), except two that meet and pass; with traffic control
  on a network that reserves its nodes it is a warning: their `vehicleLength` is too short.
- **Now, in Play** (also paused, e.g. after `exitPlay=false`): `simulean_model section=view` answers a summary line (the
  time, items held and drawn, teams) and the problems; `objects='A;B'` or `detail=full` add rows: per element its
  `content`, `drawn` (and `inContainers`: parts drawn by their carrier), `top` (how high its items pile above it, m),
  `view` (its layout: a queue's grid cells and layers, a server's slots, a combiner's assemblies with the parts
  gathered against those needed), `at` (one line per item: its place, `heading`, `look` — the model a reaction gave
  it, its body's material, a tint, the look variant asked —, `on` its carrier, `fitted` the parts fitted to it); per team each member's state, place, node or way, task and
  load (a stacker crane's carriage and forks with `detail=full`); `object=network` reads the teams travelling on the
  transport network. Refused outside Play, and with `root=` or `parameters=false` (it reads the whole run).
  `section=layout` is refused in Play: the views add objects of their own that carry no mark (items, member views, a
  milk run's tractors, fitted parts, carriers) and would read as decoration; read the layout outside Play.

The problems: an item **not drawn** (no visual, or one not shown — not those a label hides on purpose); **outside**
its element (its centre over 0.25 m outside the footprint and off the places its view draws items at); **floating**
(over 0.2 m above the floor with nothing under or over it); **inside each other** (two items' boxes entering by over
5 cm on every axis and a fifth of the smaller; a part and its carrier are not compared); a **pile** over 2 m above
its station's top; a member **off its way** (over 2 m from its route, or from its node or station while standing),
**inside an element** it does not work at; a **load** drawn over 0.5 m from its carrier, or not shown (a tugger
train's trailers are a chain: each within 0.5 m plus the train's trailer gap of the unit before it); on a train in one model (*Baggage Trains*), a load that
**sticks out** of its cart by over 0.1 m (other carriers are not looked at); a part **fitted**
to an item (a paced line's station) **poking out** of the item's own body by over 0.3 m and a quarter of its size (not
its carrier, nor wheels a little below the sills); a container
standing **askew** (one a robot keeping its load's heading has lifted, over 1° off a square heading — one that shows a
face squarely to a goods-to-person station's operator); a container at a station showing the operator **another
face** than the model presents (not while it turns). A station's row (`objects=<station>`) says, per container
presented, which face is towards the operator and which the model presents. Over a span only (between two samples):
an item **leaving out of order** — before one that was there earlier — where the view says its order (a paced
line: a warning, the line was jumped; a Multi Server's slots: information, they overtake by design). What the visual
reactions met (above): a **pose jump**, an item **late** for its chain, a **part shared**, a chain **compressed**. Boxes only:
read them as where to look, then fix the layout (a larger pad, a lower capacity, a station's points) and check again.

## A picture, when one is wanted (`simulean_capture`)

- One small picture at the end: the default is 960 × 540; `size=thumb|small|full` (320 × 180, 960 × 540, 1920 × 1080).
  Every capture answers the check's `problems` first.
- The report's picture from a view you already set: `simulean_capture view=Overview` (its framing and its check);
  never rebuild a view's angles by hand.
- A slide picture without the connection bands: `connections=none` (default `flow,lists,network`; `all`, or groups).
  `path=` writes the PNG there (relative = to the project; `.png` added, its folder made) — for the report's own
  folder.
- The `framed` line counts each team's members; in Play the edit-mode previews give way to the run's members, so the
  team's place is framed and the line says none was framed by a preview.
- Many shots: `shot=all` makes **one** contact sheet (a thumbnail per Recorder shot, labelled; a red label marks a shot
  with a problem) instead of one capture per shot. A shot (one, or `shot=all`) is pictured as the take shows it: no
  connection bands or marker discs unless `connections=` asks for them, and with its `views=` switched (put back after
  the picture); every answer's `overlay` says what was drawn. A view that draws only in a run (the heat maps) needs the
  capture in Play (`at=`); there it is drawn at once, with its legend in the picture (and in a take). Without a shot,
  `views=` on the capture itself does the same for one picture: `simulean_capture at=600 views='Footfall Map'`
  (`'-Element Label'` hides one; not with `check=true`, `shot=all` or `screen=true`).
- Pictures are written under `Recordings/Captures/`; delete the ones nobody needs (`simulean_results action=delete
  path=…`) and name in your report what you keep.
