# Changelog

SimuLean follows [semantic versioning](https://semver.org/) for its features; while the project is young, a minor
version may still change model keys or scene formats — each such change is listed under **Breaking changes**, with what
to do. Seeded results may change between minor versions when a random stream draws differently. A third number (1.6.1) changes
neither, except where a fix corrects a wrong figure.

1.1.0 and 1.2.0 were development milestones, not released separately: 1.3.0 is the first release after 1.0.0 and
contains all three sections below.

## 1.6.1 — 2027-01-01

- **For who moves from 1.6.0: three things that a model could do are now limited**, so that a model of another person cannot start a program, nor write in your database or your files. If yours did one of them:
  - *Ffmpeg Path* of a recorder starts only a program called ffmpeg, on this computer and outside the models' folder. One with another name has to be renamed, and one on a network copied here, or put on the PATH.
  - The query of a data table or of a `sql:` source may only read (`SELECT`, `WITH`, `VALUES`). Write in the database apart from the model, with `simulean_query` or a script of your own.
  - The *Model Extractor* writes in its own folder only.
- **Files say the version that wrote them**: a model, study or batch file has the version of SimuLean and its random generator. Reading one of a newer version, or of one that drew its random numbers in another way, warns that the figures may differ, and a
  refusal says which version wrote the file and what to do. The runner says it in its answer, which has its own version too, and so does the Python module. Files of before are read as they were.
- **Model files with a *Milk Run* of 1.5.1 or earlier open again.** 1.6.0 refused them all (`no setting 'tourMode'`), also those with fixed tours, which its notes said would go on: the settings of the on-demand mode that they carry are left out with a
  warning, and the results are the same. A `tourMode` that is not `Fixed` is still refused, now with what to use instead.
- **A scene with an on-demand *Milk Run* of 1.5.1 or earlier says so.** Since 1.6.0 it became a run of fixed tours in silence, with other results. Now it is told when the scene is opened, and Play, *Run Headless* and experiments refuse the model until you
  replace the milk run by a team with rounds or accept fixed tours (*Use fixed tours*, in its Inspector and in *Model Check*). Saving the scene does not lose it. Milk runs on fixed tours go on as they were.
- **The pieces of *Shipbuilding* that 1.6.0 took away are back for the models that use them**, out of the Library, until 2027-12-29: `BlockWorkspace`, `ShipBlockFlat`, `ShipBlockCurved`, `MaterialKit` and the five `Stage…` prefabs. People stand at the places of
  a station's model, so without `BlockWorkspace` the *Block Process* of 1.5.1 took 103 hours instead of 94: it gives its results again.
- **Looking at an experiment no longer changes it.** The Inspector of an *Experimenter* or an *Optimizer*, and the *Experiments* window, replaced a metric whose statistic is not in their list (`tally:win:mean`, set by a command) by the first one, *input*, just by
  drawing it, and the next run gave other figures without a warning. What is saved now stays and is shown. The same for an option of a scenario that the element no longer offers, a yes / no
  written in another way, a built-in field of a list (`item.weight`) and the look of a person. **If you set such metrics with 1.6.0 or before, check them in your scenes.**
- When Play cannot run a model, the panel over the Game view says *Does not run* and why. Before, the reason was only in the Console.
- **Fix: a model corrected in Play after it did not run gave wrong figures.** Play, an error in the model, its correction in the Inspector and *Run* again without leaving Play: what the expressions read by name (`content('Buffer')`) was of the model that
  had failed, always 0, without a warning. Now it gives the results of a model that was right from the start. A model that starts at the first try gives the same as before.
- *Model Check* and the Inspector no longer ask a milk run for a *Location* node, which it does not use: its places are the depot and the stops.
- ***Model Check* and `simulean_validate` name the prefabs and 3D models that are not in the project.** The model of a station is told apart, because people and items can stand elsewhere without it and the results change; until now the advice was to remove it.
- **The model card says the version that last saved the model** (*Saved With*).
- **The guides are complete again.** [What each element does](docs/guide/elements.md) has the ones that were missing — the cross-belt sorter, the nine of *Continuous*, the third way of making arrivals (a rate that changes during the day) —, an index by pack, the
  tools, and which element each preset is. New: [when a model does not do what you expect](docs/guide/troubleshooting.md), your data from Excel, how to make a fair comparison, and an [index of the guides by topic](Assets/Docs/README.md). What was
  out of date is corrected, among it that a *Conveyor* has its travel time, and that a condition on what a queue holds is looked at again by itself.
- **A page of the wiki about [versions](docs/wiki/Versions.md)**: which to use, what the numbers mean, how to move your models to a new one and how to go back.
- **Left out of the notes of 1.6.0**, for those who write C# against the engine: `Element.PrepareForEntry` has one more optional parameter, `further` (a class that overrides it needs it to compile); `RunInfo.Warnings` is a list of `RunWarning`, no longer of
  texts; `SimContext.DeriveStreamSeed` returns a `ulong`.
- **Tutorials** (*SimuLean ▸ Tutorials*, and *Models ▸ Tutorials* in the SimuLean window): 15, in one list from basic to advanced. A card says what to do in a small model and ticks each step; *See it finished* opens the model that the tutorial ends with, as one of
  your own. After *First Model*, the guided tour of 1.6.0, come *Simulation against Theory*, *Decisions*, *Design of Experiments*, *Signals and Reactions*, *Lists*, *Shared Resources*, *Setups and Sequencing*, *Layouts*, *Vehicles and Network*, *Input Data*, *Failures and Shifts*, *Roads from a Map* (it
  needs the *Roads* pack), *Connect a Planner* and *Optimisation*. They take the place of the scenes of *Examples · Tutorials* (`01_MM1` … `05_Workshop`); models copied from those stay as they are. A tutorial left
  half done in 1.6.0 starts again. A step that asks to look at a result waits for *Next* and says what there was to find; *Back* shows the steps before; *Repeat* follows a tutorial again in a new model. The card is always whole in the view and clear of Unity's axes: a long step scrolls.
- **The *Models* tab has three pages**: *My models*, *Tutorials* and *Examples*. The models made in a tutorial are apart, at the end of yours. An example that you open says that it is your copy and where it is kept, the search tells what the other pages have, and the examples of a pack are together.
- **A model as one file**, to send it or hand it in: *Export…* in *My models* (*SimuLean ▸ Export Model…*) writes `<Model>.simulean`, and *Open file…* (*SimuLean ▸ Open Model File…*) brings one in as a model of your own with the name of the file, never over another. The file takes
  the scene, the card, the layouts, the data files and the choice rules, and says what stays out. Opening asks first when the model brings code, would start or reach something on your computer by itself (it lists what), needs a pack or comes from a later version. For agents, `simulean_models action=export` and `import`.
- **The drawing of your plant under the model** (*SimuLean ▸ Floor Plan from a Drawing…*): choose a DXF and its layers; drag a rectangle to leave out the title block; measure something that you know, such as a door, and give the plan its right scale if it has another; *Place It*. It needs no other program.
  It draws lines, polylines, curves, double lines and the outline of filled shapes, inside blocks too; texts, dimensions and hatches are left out and counted.
  Bringing a new version of the drawing takes the place of the plan, where it stands. The plan is kept with the model and goes with it when it is exported. A DWG has to be saved as DXF in your CAD program.
- **Education, a new content pack**: practicals for a course of simulation or operations, each with its statement and data and, apart, its solution with the model, the expected figures and a marking guide. The five are *Variability*, *Packing hall*,
  *Routing rules*, *Push against pull* and *Constant work in progress*, each with the machines it speaks of in 3D: washers, dryers, checkout tills and a self-service one, a crosscut saw. Four begin from a start model. Library ▸ *Pack content* ▸ *Install*, and open `Assets/SimuLean.Packs/Education/README.md`.
  The statements and the solutions are also in Spanish (`Statement.es.md`, `Solution.es.md`).
  Each statement has a flow diagram. `SimuLean-Practicals.zip`, among the files of the release, has the statements and the solutions in Word and HTML, for lecturers to change. These texts and diagrams are under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/); the models stay under the GPL v3.
- **An introductory wiki** ([`docs/wiki`](docs/wiki/Home.md)), for lecturers, students, researchers and developers: the first steps (install, the first hour, the words, what confuses people at first, how to change the look of a model or put a floor plan under it, how to send a model), working with an AI, teaching (a learning path, course plans, practicals, the class, the computer room), research, and changing SimuLean itself. In English and in Spanish ([`docs/wiki/es`](docs/wiki/es/Inicio.md)).
- **The moving pictures of the README** (the warehouse of robots and the car plant) are recorded again, larger and sharper.
- **An AI agent is connected by opening the folder.** The project brings the connection for Claude Code (`.mcp.json`): open it in the project's folder and accept the server. It offers the SimuLean commands and the two of Unity
  that compile a choice rule, and none that deletes assets, closes the editor or runs code. The other agents are connected with `unity mcp configure`, as before.
- **The test gate after each edit no longer comes turned on for Claude Code.** It ran the developers' tests on whoever built a model with an agent, and reported failures where .NET was not installed. Who changes SimuLean turns it on as
  [CONTRIBUTING](CONTRIBUTING.md) says.
- **The look of a machine in one place**: the *Visual* section of a station's Inspector. *3D model* shows the model that is seen: drop a prefab or a model file there, or choose one, and the machine takes that look; empty it to go back. *Look* offers by name
  those it comes with, *Turn* turns it, and *More of the look* hides parts of the model, chosen by name, or shows a mark on the floor or nothing. A notice gives the size when the file does not seem to be in metres. It works on several elements at once and
  is undone in one step. The *Station Model* component goes on holding these settings and is no longer drawn apart in the Inspector. `simulean_set` refuses an element or a team as a model, and warns when the model would be drawn over a body made of objects under the element. A Source, a Queue and a Sink take a
  model as well, at its own size: before, their thin pad flattened it.
  The hospital doors of *Emergency Department* and *Surgical Block* stand up and open; they lay flat on the floor.
- **Metrics of an experiment or a search**: the *Model* scope offers the *Model KPIs* of the clock, and the *Element* scope the item statistics of the element (`tally:NAME:mean`…).
- **The name of a metric** may have spaces, accents and signs: *Pick 1*, *Mean wait*. The results, charts and files show it as you wrote it. In a formula (the fitness of a search, a `derived` metric) it is written with _ for anything that is not
  a letter or a digit: `Pick_1`, `Pick_1_p80`. Two names that would be written the same there are refused, with what to do. The names in use stay as they are.
- **Experiments window**: a decimal comma typed in a scenario is read as a point, as it was when pasting. The help of *Warm-up Time* says that 0 takes the one of the Simulation Clock.
- **Simulation Clock**: its Inspector shows *Warm-up Time*, which until now only the commands and scripts could set.
- **Two reactions added to one element with *+ Reaction*** had the same name, and the model did not run: each has its own now. A team with *Straight* or *Grid* travel is no longer said to need a home node.


## 1.6.0 — 2026-12-29

**In short**

- **A new interface for the editor**: a guided tour that makes a first model with you, a *SimuLean* menu, a map of the model with its logic, a check that lists its problems, inspectors that show the usual first, experiments and optimisation in one
  window, and results by kind of model with a report to send.
- **An airport**: a pack and the example `Airport_Baggage`, a day of 90 departures through check-in, screening, sorting and make-up.
- **A whole ship**: a block shop, a panel line, a paint hall, a turning station and the slipway or dock where the hull is put together, each made from its sizes.
- **Roads**: networks from real maps, vehicles with several loads per trip, and planners of your own that decide the rounds.
- **Several layouts of one model**, made by hand or by an agent and compared in a study.
- **Seven search algorithms**, which can be compared on your problem, and models evaluated from a Python program.
- **Many fixes of results that were wrong without a word**: update if you use 1.5.1.

**Before you update**: results with a seed change (another random generator), models with shifts and *Stop When Empty* that ended too early now go on, and three pieces are not compatible: the on-demand mode of the *Milk Run*, the scenes with the earlier cross-belt
sorter, and the prefabs of the Shipbuilding pack that were replaced. A model with a negative time typed in it, or with a routing expression that gives a text, is refused now. Each says below what to do.

**All the changes**

- **A guided tour** (*SimuLean ▸ Guided Tour*): a first model made with you, from arranging the windows to an experiment that answers a question. Each step is ticked when it is done, can be done for you, and is there
  to go on with another day.
- **The front page starts from what you want to do**: in the Unity editor, with an AI agent, from Python or in C# without Unity, each with its first steps complete.
- **SimuLean has its own menu in the menu bar**: what was under *Tools ▸ SimuLean* is there: the windows, what is done to the whole model, and the maintenance in a submenu. The bar of the Scene view
  has what is done in it with the mouse. What comes from a file (roads, a table) is in *Build ▸ From a file*. A button beside Play opens the window.
- **The SimuLean window has six sections instead of eight tabs**: the library and the model are in *Build*, the tables and the fitting in *Data*. There is more room around
  what each one shows.
- **Model Map** (*SimuLean ▸ Model Map*): the open model as a drawing, by its flow or as in the scene, with the decisions of what is chosen in sentences. Its
  search also tells each place that sets and each that reads a label, with filters by place, object and decision. Read-only. In dark or light colours, and exported as a page to explore
  (HTML), a diagram to edit (SVG) or a picture (PNG). *Follow an item* goes through the model step by step, and *Busy* shows how much each one works.
  It takes the place of the *Model Logic* window: the decisions of one kind are read together, each has its counters in Play, and *Export ▸ Logic as text* gives it all
  to read elsewhere or to hand to an assistant.
- **Model Check** (*SimuLean ▸ Model Check*, and *Validate* when something is wrong): the errors, warnings and notes of the open model in one list. A click goes to
  the element, and a button fixes it where a fix exists. A scene without elements offers a new model, an example or the last model.
- **Inspectors show the usual first**: an element's main figures under its name, its usual settings, and the others in *More*, which names those you changed. A
  distribution is drawn under its parameters, with its mean, or says which of them is wrong. A team's inspector is in sections, and there is more room between the rows.
- **Several elements at once**: *Copy settings from…* gives them the settings of one, and *Element Table* (*SimuLean ▸ Element Table*) shows them with a row each and a first row that
  sets all. With several types selected, the inspector offers which one to keep.
- **Experiments in one window** (*SimuLean ▸ Experiments*): parameters, scenarios, metrics, runs and results in order, with *Run* and its progress always in sight. The
  scenarios are copied to and from Excel as before, and now also read from a CSV file. The SimuLean window shows a run's progress in every tab.
  *Run Only* runs the scenario selected in the table, alone. The search for the best values is set up in the same window: *Experimenter* or *Optimizer* at
  the top, and either starts from the parameters and metrics of the other.
- **A model evaluated from Python**: *Export for Python…* in the *Experiments* tab of the SimuLean window writes the open model, a module that needs nothing installed and a script to start from. A program
  of yours gives values to any parameter, many candidates at once and in parallel, and reads any metric with its interval; the examples optimise with SciPy and with Optuna, one of them
  with two objectives. What it saves opens in the Results tab. See `Tools/Python/README.md`.
- **Results that suit the model**: a view for each kind of model (general, manufacturing, logistics, service), proposed by itself and changed in a menu. One scenario
  and one to compare it with are chosen for the whole tab; a table by element sorts and draws the column you click; *Other measures* has every statistic left, those of
  the modules too. Each figure says whether its difference is better, worse or not clear, each row shows how the element spent its time, and *Over time* compares the two
  scenarios with the values under the pointer. You can choose blocks, columns and figures and save them as a view of your own.
- **Charts are made from what you want to know**: *New chart* asks for the question (compare scenarios, follow it over time, see how time is spent…) and draws an answer
  at once; what, of which elements and in which scenarios are chosen from menus, in the Results tab itself. *Keep* saves any chart of the tab. A saved chart is renamed there too.
- **Sections that fold**: your models, each kind of example, the library's sections and packs, what the model has and the data tab have headings that fold, remembered on your computer, and a
  button for them all. A group with more than twenty objects is listed by kind. Each pack has its colour, on its button, its section and its examples.
- **The Data tab says what each part is for**, and keeps the tables where SimuLean saves results apart from yours. *From a file* in the library brings in roads or a table.
- **The search can minimise**: the *Goal* of the Optimizer is to minimise the fitness, as a new search does, or to maximise it, without writing it negated.
- **Several optimizers or experimenters**: the name at the top of the *Experiments* window changes to another, duplicates the one shown or makes a new one.
- **How long the runs simulate** is said where it is set (also when it is left to the clock), at the top of the *Experiments* window and with the results.
- **Which algorithm suits the problem**: *Compare with…* in the Optimizer adds other algorithms. All have the same number of candidates and the same runs of each, and search several times with
  other seeds. The Results tab shows how far each one stays from the best found, what to expect of it and how soon it finds it. Commands: `algorithm='genetic|annealing'`.
- **Report of the results** (*Export ▸ Report of this view* in the Results tab): what the tab shows, with its figures, tables and charts, in one HTML page to send, print or save as PDF. Its tables
  are sorted by their headings and it needs nothing else to open.
- **Five more algorithms in the Optimizer**, each with a line that says when to choose it: *Simulated Annealing* improves one solution by small steps; *Tabu Search* suits whole
  numbers, options and orders; *Differential Evolution* suits real numbers; *Bayesian Optimisation* learns from each candidate which one to try next, for models that take long to run (with quick runs the others end sooner);
  *Every Combination* tries them all when they are few.
- **Export asks for the format**: Excel, CSV, JSON or the project database, in the Results tab and in the clock's quick run; the tab's tables can also be saved for a LaTeX document.
- **The Optimizer answers as the Experimenter does**: *Validate* and *Run Optimization* say beside the button everything that is missing, how many runs the search takes, and its progress. When every
  candidate gives the same fitness it says so. The Results tab has *The search*: how the best improved and the candidates, best first.
- **The Results tab no longer slows down with a large model**: the rows in sight are the ones drawn, and long lists start with the first.
- **One way of telling things**: a short confirmation is a small line at the edge of the window, no longer large letters over the scene; what has to be read stays under the button that was
  pressed, and a dialog only asks. Several answers that were only in the Console are now where the button is.
- **Undo of a slow drag with *Place***: it gives back the whole move, and the scene is marked as changed.
- **Where an item goes after waiting too long** (a queue's or a process's *Timeout Target*) is a connection like the others: drawn in the Scene view and in the map, and an element
  fed only that way is no longer said to get nothing.
- **A distribution that cannot be** (a minimum above the maximum…) is now an error of its element, in the inspector and in *Model Check*.
- **One SimuLean bar in the Scene view**, beside Unity's own, instead of three panels that covered each other: aligning, distributing, connecting in order and selecting
  by type are in *Selection*, the connections drawn in *Links*, the layouts in *Layout*. A line at the top says what a tool is doing.
- **One set of colours for the states**, each with a symbol: the Hierarchy marks an element's state in Play as the charts, the HUD and the inspectors do
  (blocked was red there and orange elsewhere). States that had an arbitrary colour in the charts — starved, waiting for traffic, charging, held, a tank full or
  empty — have one of their own. In a narrow Hierarchy an object's type no longer covers its name.
- **Items that arrive together, on a lorry or a carrier**: with *Carrier Column* in a Source on a schedule, the items of several rows come on one; a Separator empties it and lets it go.
- **Gantt charts that are zoomed** (Results tab ▸ *Timeline*): the wheel zooms in time at the pointer, a drag moves the window, a slider sets it, a double click goes back to the
  whole run. What is told follows the room there is: a plan with more tasks than fit has a row per floor or per place, then one per task, and the bars say who works or what
  was waited for once there is room to write it. A saved chart can follow the run on a dashboard (*Last*: the last time units).
- **Charts of long runs cost what they show**: a dashboard refreshed in Play no longer copies the whole history of the run each second, and the Results tab makes
  each table when it is first needed. In a run with 320,000 state changes, a refresh of a chart of tasks went from 183 MB and 230 ms to 1.2 MB and 1.5 ms.
- **The names of the rows of a Gantt chart** no longer go missing when there are many: every row drawn has its name, in a smaller size when the rows are thin,
  and the note of the rows that do not fit has a line of its own.
- **A network of tasks as a building site needs it** (Assembly Station): a task may follow another from its start or its end, with a time between (concrete
  that cures) or an overlap; it may have an earliest start and end, and a place where its crew works. The tasks can come from a data table with a row each
  (*Tasks Table*), as a plan is exported. Two factors make their times uncertain: one drawn for each task, and *Works Time Factor*, drawn once for all the tasks of a job, for the delays they have in common. Models that use none of it give the same results, but for one correction: a task with settings of its own over the
  station's team (a priority, a preemption) keeps the crew that the station names (`processBy.crew`), which it lost.
- **Shared equipment load by load** (Assembly Station, *Loads* of a task, column `loads` of the *Tasks Table*: `crane:40:0.1`): a crane or a hoist brings the loads of
  a task one by one and serves other tasks between two, while the task's crew stays; the work waits for a load that is not there. Held for the whole task, as
  a resource is, a crane looks like the bottleneck of works that it only serves now and then.
  The results tell the time that each task stood for a load (`wait_loads` in the tables *Tasks* and *Task summary*), and whether that is what fixes the end (`critical_cause` = `loads`). Models without loads give the same results.
- **The order of the works, and the search for the best one** (Assembly Station, *Task Rule* and *Task Order*): where several tasks wait for the same crew or crane, who goes
  first is given by a rule (the longest way to the end, the most work after it, the shortest…) or by naming them. The Optimizer looks for the best order (`Site.taskOrder=*`), alone
  or with the number of crews and cranes, starting from the present plan and the simple rules. A fitness may ask for the end that a plan can promise and not its
  mean: `-end_p80` is what 80 of each 100 replications do not pass. Models that use none of it give the same results.
- **What delays the end of a plan of tasks** (Assembly Station, with *Record timeline*): the results keep each task of each job — when it could start, when it
  did, what it waited for (another task, a delivery, a worker, a crew and who had it) — and which tasks fix the end of the job, through the crews
  too. Tables *Tasks* and *Task summary* (over the replications: how often each task fixes the end, and between which dates it ends) in
  every export, and a Gantt of the tasks in the Results tab and the dashboards. An export to the project database no longer writes into a table of
  the user's that has the name of one of the results: it goes beside it, as `results_<name>`, with a warning.
- **Another random generator: every result with a seed changes.** The draws come from xoshiro256**, SimuLean's own code, and the seed of each stream has 64
  bits instead of 31. The former one, .NET's `Random` with a seed, makes each draw the exact difference of two earlier ones, and the waits of a loaded queue came
  out low (about 1 % at a load of 0.95). The averages of the reference models stay the same within their confidence intervals;
  the figures in the examples' cards and in the guides are measured again.
  **To reproduce results published with 1.5.1 or earlier, use that version**: the same seed gives other numbers now.
- **A station that secures its people before the part fills all its places** (*Before The Part*, `processBy.acquireBeforeEntry`): with several places and
  several items waiting, it asked for one person, took one item and asked for the next only when an item left — four jobs with four operators ended one after
  another. Now every waiting item asks for its own, up to the free places, and people who walk set off at the same time. An item that walks or is
  carried in sets off with its own person secured (two could count on the same one, and the station then stalled); people no waiting item needs go free.
  **Results change** in models with the option on a station of several places or that items walk or are carried to: in the surgical block the first cases on time go from 78 % to 98 % (its admission desk served one patient at a time), in the
  emergency department the stays within 4 hours from 71 % to 73 %.
- **A free place is offered to everyone who waits for it.** Three cases in which an element waited beside a free place, some for good:
  - behind a queue, a Delay, a Multi-Server or a Combiner that feeds several stations, the next item reached an idle station only when another one freed
    a place: now it is offered as soon as it is the first in line;
  - two elements feeding one buffer: when the items of one went straight through it (or to another destination), the other was not told that the place was
    still free, with or without *Reserve Exit*;
  - a station with *Reserve Exit* before several stations with *Before The Part* never started; and before one of them, its item went in without waiting for the
    operator.

  Models with these cases end sooner or get through more items; the others give the same results. A queue whose people walk to the next element now shows
  BLOCKED, not PROCESSING, while the next in line waits for room.
- **Routing to the element each item names** (*Toward Destination*) can be set in the scene and saved with the model; until now only a study or a model file could.
- **`observed()` in a model KPI**: the time its statistics cover, without the warm-up. The KPIs of `Automotive_Plant`, `Fulfilment_Centre` and
  `AMR_Warehouse` use it: with a warm-up other than their own they gave wrong rates.
- **Two mistakes that stopped a model in silence are now warned about**, by the check and by the run: work that asks for more people than its team has,
  and a reaction that names a level threshold its tank does not have.
- **Wheelchairs have their place**: at a couch without a place for a carrier (the triage and consultation rooms) a wheelchair stops beside it, no longer inside
  it, and the *Small* and *Large Waiting Room* have room for four, so they no longer wait outside the walls. `simulean_capture at=` counts a wheelchair drawn
  inside furniture. Waiting rooms already placed in a scene stay as they are: place the preset again.
- Mistakes that passed in silence are now warned about by `simulean_validate`: a place label (`slotLabel`) that names no place, a routing or a place read from a
  label nothing sets, and a `mobility` word the views do not know. A team that travels on a walk grid without one is told so by its name, with the fix.
- **Values that look like a slip no longer pass in silence.** Refused: a time typed below 0, and a load size that no member of the team can carry. Warned about, in
  the check and in the results of the run: a distribution or a formula that gives times below 0 (they count as 0), `rand()` compared with a percentage, a station
  connected to nothing, an item that goes round a sorter or a carousel with no chute for it, an answer awaited for longer than the lane takes, and a flow station's
  yield above 1. **A model with a negative time typed in it no longer runs:** write 0, which is how it was read.
- **A routing expression that gives a text is refused.** `item.dest` holding the name of an element counted as output 0, and every item went to the first output without a
  word. The check tells it where the label's values are known, and the run stops at the first such item, naming the element, the expression and the text. **A model that routes
  that way no longer runs:** use *Toward Destination* for a label that names an element, or compare the text (`item.kind == 'big' ? 1 : 0`). A text that reads as a number (`'1'`)
  goes on working. A reaction that releases a stack by its position refuses a text too (it released the first), and so do
  the number of items that a reaction releases from a queue (it released none) and the rate that it sets (it stopped the flow).
  A label that an element of the model writes by itself (the quantity of a flow batcher, the count of a stacker) is left to the run: a text that another
  source gives it refuses no model.
- **A text where a number goes is told, everywhere.** A process time, a priority, a due time, a load size, a routing or lane score, a max wait, a probability,
  an item statistic, a list's formula or a KPI that gave a text (`'long'`, a label holding a word) counted as 0 without a word: a station worked in no time, the
  urgent job went last. A formula that always gives a text is now refused; one read in the run still counts as 0, and the run warns with the text, what
  replaced it and how many items it happened to. An item statistic of a text that reads as a number (`'7'`) now counts it (it was left out).
  A list's or a team's order by a label (`item.p desc`) follows the same rule: `'high'` ranks as 0 and is told, and `'10'` ranks as 10 (it ranked as 0).
- What a layout moved is told alike each time when several objects have one name: three benches moved together could be told as three different moves.
- **A warm-up that the run does not reach** is refused when it was asked for (`horizon=3600 warmup=5000`), or when the model's own run ends before it; the
  statistics were those of the whole run, without a word. A run made shorter than the model's own, and one that ends by itself before its warm-up, are told.
- A list that only a reaction fills is told when a station takes items from it: the reaction puts values in it, and the station never got one. A team that goes in
  straight lines over a map is told also with one station alone on the map and no home. A turn time, a re-route retry time or a speed when loaded below 0 is refused.
- In a study, what the check says of a team or of the model names the scenarios it is said of, when it is not said of all.
- **The size of a wall, column, strip or crane of the building kit, or of a robot cell's fence, set by an agent or a layout, builds it again at once.** The
  old one stayed until it was rebuilt by hand, and a walk grid was baked round it.
- **The longest wait of the traffic** (`traffic.wait_max`) is measured wherever there is traffic control. Where the network does not reserve its nodes it
  read 0 although vehicles had waited.
- **An optimisation whose runs end before the model's warm-up** says so, as a study does, or is refused when the model never gets past it. The warning stays with
  the results of both, also when they are read later. A longer
  `horizon` is now enough where the model's own end is before its warm-up.
- **A size that a piece of the building kit cannot have** (a wall with `length = -5`) is refused by `simulean_set`, with its limits.
- **Two conveyors far apart whose items a team carries**: the check looks at the `transportBy` of the first, the one that sends. It looked at the second's, so it kept
  quiet about items that jumped and warned of items that were carried.
- **A place on a road that the import left out says so**: why it was left out (a one-way road, or the metres missing between it and the rest), before a larger `reach` is
  thought of; and with one, that the place was taken to another road.
- A misspelt label is answered with the label it looks like; a search range given from high to low (`8..1`) says how it is searched.
- `simulean_repeat` says what the copies lack or share with the original (`notes`); renaming an object no longer advises changing the texts of another whose name holds
  its own (*Desk 2* for *Desk*); `simulean_hud_interact` opens the Experiment and Results tabs. The check of what a run shows looks at sorters and carousels too, and
  choosing one in the HUD shows it.
- **Rooms are easier to build with**: a second room of a kind gets names of its own for its element and its team (*Consultation (2)*, *Doctors (2)*), the answer of
  `simulean_add_element` lists them (`contains`), `simulean_types type=<room>` says what it places, and `simulean_move` and `simulean_remove` take a room whole by its name.
- **People on a walk grid reach the operating theatre**: its doors counted as wall. When the cells of a grid are too coarse for a room, `simulean_validate`
  says which `cellSize` reaches it.
- Fixed: a list setting that holds one number (the length of a conveyor with one lane) can be varied in a study.
- Fixed: a *Transfer* before a single station with *Before The Part* never sent its items; a *Combiner* with several assemblies feeding a list lost the second of
  two jobs ending together; a merge priority with a limit could repeat the same moment without end when the input whose turn it was could not enter, and
  counted as waiting an input whose items go elsewhere, but not one that held several items after its first; an item waiting at the door of a place that it went straight through could enter twice.
- **Overdue work that was never delivered has a figure of its own**, `late_open`, beside `late_done`, `due_done` and the tardiness of a team with due times: those count
  only what ended, so a team that left sixty overdue orders waiting read 0 late. The present figures do not change.
- **A run says at its end what its figures do not show**: that nearly all the work was due before it could be done (a time allowed written as a time of the run); that a place
  opens after the end of the run; that vehicles have waited in traffic for a quarter of the run and still do; how far the trips under way had come, when it is a tenth or more of the team's
  distance; and how many messages came after the wait for them had run out.
- **Settings of a team that do nothing are told by the check**: a planner that is never asked (`assignment` is not `Batch`), a planner of rounds in a team without a
  capacity, and `planLatency` or `announcementError` that no planner of the team reads. Not when the study varies what they need.
- **A reaction, or a wait, on `ItemReady` of an element that never raises it is refused**, naming what it does raise: only a Delay says that an item is ready. It never acted.
- The results say which generator made them: `generator` in the table of runs, the JSON, the results store and the Excel export (empty in older results).
- **`simulean_validate` tells more of what stops or changes nothing**, each once and with the way out:
  - a team that moves by places and an element without one, and a place that no road or track reaches: a warning that says what happens if work comes to it;
  - a speed limit typed for a class of roads whose roads have their own; vehicles with traffic control on a real map whose roads hold one vehicle at a time;
  - what a HUD pins and the model does not have, or has twice by that name; and, as information, a station that serves more people at once than its model has places.
- **Fewer warnings that were not true, and one line for each cause**: the overlaps on the floor are told together (683 lines in `Fulfilment_Centre` are now 33), without the
  joint of a belt with what it feeds or a person at the station they serve; *travel distances changed* only for the elements that a team goes to, or that items walk to or from; the stations whose people are
  kept by one same way out, in one line, and not for a sink right after the station; the stations that one downtime does not interrupt, and the machines as much lower or higher than their belts, in one line; an item without a size only at the lanes it goes through itself, not packed in another; a name is not missing when the
  same list of edits puts it back, or when it is of a part of a sorter.
- **Renaming a place of an imported map says how to keep its roads** (`nodeId`), and importing a map says which elements and teams stand where no road arrives.
- **Work that a planner's team gives by itself names the *Plan Latency*** when that is what comes too late. A step between a belt and a machine gives the
  command that takes it off with the belt still standing on the floor.
- **Layouts by hand.** The *Model* tab of the SimuLean window has a *Layouts* section, and the scene view a *Layout* bar: make a layout, open it, move, change, add or
  delete anything in the scene, and save it; go back to the base, see the differences, rename, delete. What a layout cannot keep is refused by name and the work stays.
  While the scene shows a layout its own file is not saved, so the base stays as it is. An agent saves its changes to an open layout with
  `simulean_layout action=save` without operations.
- **Layouts in the Experimenter and side by side.** Each scenario of an Experimenter may run its own layout, chosen in its inspector, its table or a paste from Excel;
  *+ Layouts* adds a scenario for each. The *Layouts* section runs the ticked layouts on the same seeds and shows each mean and its difference from the base.
  The *Results* tab says which layouts a set is of and, on request, which have changed since. `simulean_run_headless experimenter=` runs them too.
- **Several layouts of one model, for agents** (`simulean_layout`): a layout is kept beside the scene as the edits that make it from the scene as saved.
  Trying or saving one says what moved, what changes in the simulated model and which problems are new, and leaves the scene as it was; opening one shows it,
  and two can be compared. The layouts go with the model when it is copied or renamed.
- **Layouts are a factor of a study**: `layouts="base; U-line"` in `simulean_run_headless`, `simulean_run_start` and `simulean_validate` runs each one on the same
  seeds, crossed with the other factors; one that a layout does not have is not varied there. The scene is left as it was.
- **What a run did not say now goes with its results**: a walk grid or a travel matrix older than the scene, and a map of the roads that seems to lie somewhere else, are told by the
  check, every run, every study and the saved results. A map imported far from the former one is told until it is corrected or answered `elsewhere: yes` (*Another Region*).
- **`simulean_repeat`: the copies join the downtimes that stop their original**, and the answer says which copies, which downtimes and how to take one out. Before, the copies
  never failed. **Results change** in models repeated from now on, and in layouts saved with a `repeat` of a station that a downtime stops.
- **Several targets of a timetable downtime with the same key** all stop at its rows; only the last one did.
- **An open layout is named**: the HUD's title, the answers of `simulean_model` and `simulean_capture`, a run's results and a study's base say which layout the scene shows.
- Layouts: saving an open one answers as saving edits does; the new problems include what the layout check finds (a flow turned round, a gap too narrow); decoration and walls are among
  what moved; the list says which layouts no longer fit the base, and why; every sentence about a layout carries its name; a study says which values a layout changes besides
  moving things; `simulean_results changedSince=true` says which layouts have changed since the study.
- Moving a location, a work node or a home node on its own says that travel distances change, and for whom.
- Renaming something that draws random numbers says that its numbers change, as with another seed: one sentence for a whole list of edits.
- **A walk grid and a travel matrix tell when they are old.** After something they were made from has moved, their inspector and `simulean_validate` say so;
  they are not made again by themselves, since that changes the results. A grid saved by an earlier version is not judged until its next bake.
- **`Automotive_Plant`: its teams walk round the plant as it stands.** Its walk grid was older than the repaint conveyors, so maintenance walked through them;
  it is baked again with cells of 0.5 m. Its results change a little: the receiving forklifts, whose way is shorter, are busy 49 % of the time instead of 60 %.
- Baking a walk grid twice gives the same cells, also after the scene is opened again.
- `validateOnly` leaves a scene that was never organised as it was, and a conveyor's bed is drawn at its length again after an undo.
- **A whole ship** (Shipbuilding): the item *Block* has the rest of a merchant ship as kinds — bow, stern, hatch, accommodation, bridge, funnel, propeller and
  rudder — chosen by `block_kind` in the block table. The example `Block_Process` builds a ship of 24 blocks with them, and its table is a sample to start from.
- **The tour of the block workshop follows the block** (Showcases): the recorded shots of `Shipyard_Block_Workshop` run the clock at a speed of their own,
  so each one shows its stage at work, from the plate cutting to the finished block on the gantry crane.
- **The airport baggage showcase**: the example `Airport_Baggage` is a day of 90 departures — 36 check-in desks, three levels of screening, a
  tilt-tray sorter, a store of early bags, ten make-up carousels and the baggage trains to the aircraft.
- **Three more pieces for the airport** (Airport pack): the *Make-Up Carousel* with its slide, the *Baggage Trains* (also `kind=baggage train` of
  `simulean_add_team`), whose three carts each carry a load and follow the tractor in the bends, and the template *Two-Level Screening*,
  where an operator decides on a marked bag while it travels. The guide's recipes tell how to join them.
- **People and upright suitcases for the airport** (Airport pack): the looks `TravellerCasual`, `TravellerBusiness`, `TravellerSummer`,
  `CheckInAgent` and `SecurityOfficer`, male and female, for any person of the library; the item prefab *Traveller*; and the three
  suitcases standing on their wheels, for the bag beside its owner.
- A person of the scene used as an item's or a team member's model no longer shows a man and a woman in one place.
- **Loads waiting for a shuttle stand on their shelf**: a load that a lift sets down in a buffer is drawn there until the shuttle takes it, also when the storage has
  accepted it already; before, it stayed in the lift's shaft. The examples `Airport_Baggage` and `Fulfilment_Centre` show it.
- In the example `Shipyard_Block_Workshop` the cranes set the steel down on the supports of the welding stations and of the dimensional control, not
  through them onto the floor. Its times are the same.
- A crane sets the main item of a *Combiner* down where the station draws it (its item position, else the top of its model), not on the ground
  below it, from where it jumped up.
- A block set down askew by the crane is turned square between the towers of the *Turning Station*, not through them, and the claws hold narrow blocks too.
- **A Dashboard chart in a video**: a Recorder shot's `charts` also takes the charts of the scene's Dashboard by name, so a Gantt of the run grows beside the
  picture. The example `Block_Process` stands in its yard now — a hall, roads, stools under the waiting blocks, the sea — and has its shots ready to record.
- **The results of a hull** (Shipbuilding): a slipway or building dock reports the blocks and the steel erected, the hulls they make and the time a begun hull
  waited for its next block. The timeline of items calls each block by its number. The example `Block_Process` shows both live: where each
  block is over time, and the steel erected.
- **A block shop** (Shipbuilding): the template *Block Shop* joins a yard of sub-blocks and the bays where a crane lays each block's own
  sub-blocks and welders join them. The *Sub-Assembly Cell*, the *Block Assembly Bay* and the *Outfitting Station* now draw one bay for each place of their capacity, as large as the block. The
  example `Block_Process` joins the four templates of the pack and the stations between them into a yard that builds and launches a ship; the template of that name is gone.
- A block breakdown can say what the assembled block is (`block_kind`, `block_length`, `block_breadth`, `block_depth`), so its sub-blocks have their own sizes.
- An assembly station with several places shows each part arriving at the assembly it belongs to, and its people stand by the item they work on.
- **Two transport nodes with the same name are reported.** A model has one point per name, so elements at the second one were taken to be at the first, silently.
- A hall crane can be given the height of its rails (*Rail Height* of the team's crane view).
- **A paint hall made from the size of the block** (Shipbuilding): the *Blasting & Painting Hall* now draws one cell for each place of its capacity, with its
  filters and a door that shuts while a block is painted, and the block leaves in its colour. The template *Paint Shop* joins two yards, a transporter, the
  hall and its painters.
- The painters of the *Blasting & Painting Hall* are free while the coat cures, and the crane of the slipway once the block is set down: their own
  times (6 h, 1 h) were written in the presets but switched off.
- **A block is lifted to be turned** (Shipbuilding): the *Turning Station* comes with two towers made to the block's size, which lift it, roll it over and set it
  down. Before, it rolled through the floor, and a turned block was drawn sunk in the next stations.
- People who serve a Multi-Server of several places stand by the item they work on, not at the first free place.
- **A slipway or a building dock made from the size of the hull** (Shipbuilding): the *Slipway* and *Building Dock* stations now come with their berth — floor,
  keel blocks, staging, crane rails, sea or gate — drawn from the hull's length and breadth and drawn again when you change them; a dock is a real pit in the
  floor. The template *Erection Berth* joins a block yard, a rail crane, welders, the slipway and the launch, and the example `Block_Erection` erects twelve blocks.
- A level-luffing crane takes a load where it lies and sets it down where it will rest, over the obstacles between; before, its hook went to the station's centre.
- A launched ship keeps its heading and the shape of each of its blocks; before, it turned a quarter and every block took the size of the largest.
- **Large scenes with waiting operators no longer stop for a moment every second**: the free standing places are searched for once a
  run, not again and again.
- A vehicle on a fast clock stands along the last track it drove when it arrives; before, it could stay across its lane, with the
  heading of the last track that was drawn. A vehicle that drives either end
  first and waits for its first track no longer turns round meanwhile.
- **A team's trains bend in the turns.** A member prefab made of a tractor and carts with hitches (`Hitch_Front`, `Hitch_Rear`)
  follows the way the tractor drives, cart by cart, with the bags or boxes each cart carries; before, the whole train turned as
  one long body.
- **Vehicles that carry several loads per trip** (any team that travels: robots, forklifts, vans): the team's *Capacity* and *Rounds*
  (`capacity`, `rounds` = `SamePickUp` or `AnyPickUp`, `fillWait`, `waitAtEachPickUp`, `dropOrder` = `Nearest`, `AsLoaded` or `LastLoadedFirst`, `oneDrop`) and each load's *Load Size* (`transportBy.loadSize`). *Not Before*
  (`transportBy.notBefore`) makes a carrier wait until its destination takes the item. New team results: `rounds`, `round_loads_avg`,
  `round_fill_avg`, `round_time_avg`. Guide: `Assets/Docs/Resource_Primitives.md`. Models without a capacity run as before.
- **Breaking: the Milk Run keeps its fixed tours only.** Its on-demand mode (`tourMode = Dynamic`, with `policy`, `assignment`, `oneStopPerTrip`,
  `fillTimeout`, `loadTimeout`, `requestOrder`, `deliveryOrder`, `requestFields`, `pickups`, and in scenes `vehicleView = ModelPart`) is now a team with rounds, so a planner can
  decide them too. To convert one: a Resource Team with `capacity` and `rounds` (`oneDrop` = one destination per trip, `fillWait` = the fill
  time-out, with `waitAtEachPickUp` the load time-out; `dropOrder` = the delivery order; `requestFields` are formulas in the team's request order), set as
  *Transport By* of each origin, which is connected to its destinations with `offerOrder = AnyAccepted`. The lifts of the *Shuttle AS-RS Aisle* preset and the
  **Fulfilment Centre** showcase are converted; place the preset again in your own scenes.
- `SavingsRounds` no longer sends a vehicle to wait at a place that does not take its load yet (`notBefore`): it leaves in time to be there when it does
  (parameter `GoEarly` for the former way). Any planner may say when it wants to be asked again (`AskAgainAt`, `askAgainAt`).
- Planners in Python: `--replay` tells what SimuLean would refuse of a plan (`check_plan`), an example question with rounds, and the fields of the exchange listed in the guide.
  `milp_rounds.py` counted a drive with something on board from a delivery to a pick-up as an empty one, and left everything out when one load fitted nowhere.
- Loads for a lane with slots that were never collected when every free slot was kept for others on their way; a round that collected on the way for such a lane
  and put loads down in another order than the team's; free vehicles that took turns at a charger for ever when the drive to their parking used up what they had charged
  (what it uses to park after a charge does not count for another).
- Importing roads says where they stop short of one another (up to 25 m) and what joins them, proposes a layer's own column of directions instead of none, and says at what speed the way to a place is driven.
- `simulean_validate` warns before a run of the places that a team has no way to, or no way back from, of a team with no members and of a shift with no hours. A
  run says when nobody can get to work that waits, or to a charger; `simulean_diagnose` names the vehicles that are stuck, says until when one waits at a
  closed place, and counts the loads on their way.
- A study refuses a team of 0 members, or a zone, a track or a node with a capacity that cannot be; before, it ran with another number and did not say so.
- `simulean_validate` says which factor of a team changes nothing (`fillWait` without rounds, `planLatency` without a planner…) and which metric counts nothing (`late_done`
  where no load has a due time reads 0). An option given by its place in the list has to be there: `rounds = 7` ran as the last one.
- With a warm-up, the inspector's shares and rates count from its end, and of a vehicle it shows the loads it carries.
- A number typed in a scene is the one the model gets: 0.7 was 0.699999988, so three loads of 0.3 did not fit in 0.9.
- With traffic, a vehicle that sets off to park or to charge and gets work in the same instant goes to it from where it stands; before, it drove the whole first track and
  back. One taken from an empty trip before it leaves counts no distance or energy for it. More urgent work that comes while a vehicle drives on to the node where its
  last trip was cut goes first. In a batch with a period, urgent work takes a busy vehicle at once also when the only other ones are off duty or broken down.
- Loads that a round collects at one place are loaded in the order of the requests, also when some of them open later.
- `OptimalAssignment` and a batch give the first request the nearest member when every pairing costs the same, also when the distances have no exact sums.
- A plan that takes time (`planLatency`) takes effect exactly then, also between two times of the *Batch Period*; a planner is told where a busy vehicle will park, and an answer
  with a field misspelt, said twice or of another kind is refused with its name. `SavingsRounds` no longer leaves behind a load that would then be late.
- Importing roads: places drawn as outlines (a supermarket's building) are found, places with the same name are numbered, a road joins itself, data across the 180°
  meridian or far from the equator measure right, and a file in another encoding is refused instead of read with wrong letters.
- Vehicles that stop: a charge that a stop interrupted ends at the level asked for; a member whose break began as its task ended goes home after it; the charger it leaves is
  offered at once, and whoever a stop leaves with nothing to do is driven past at once; urgent work that came while everybody was stopped takes a busy member when it is back; a stopped vehicle no longer unloads when its destination opens.
- Under traffic control: a vehicle whose break begins as its task ends is driven past, as one stopped later, and no longer closes its track for the whole break; a trip cut short on a level
  crossing ends past it; a cycle of waits that closes at a level crossing is opened whoever comes last; waits that end because the trip does are counted in `waits`, `wait_total` and `wait_max`.
- *Assignment* = Batch: all that is asked for at the very instant of a *Batch Period* is matched together.
- `SavingsRounds` counts with a vehicle's planned stops when it orders its rounds, and a planner is told whether a vehicle ends its work before one (`finishesFirst`).
- Importing roads: it says when a file lacks points of its roads, when two files number their points alike (they were mixed) and when a point is very far away, which made it take minutes; a road
  that ends under a bridge is not joined to it. Buildings with two courtyards side by side keep them, and a long hall near a place is raised though its corners are far.
- *Parameterized* routing follows a parameter of the model set from code, as it always did; its help said an item label.
- A vehicle that stands with its body over a level crossing is a warning: the rail cannot close it until the vehicle leaves. One taken back from an empty trip no longer enters
  a full zone or a closed crossing.
- A model started again gives the same run also with *Round Robin* and *Shortest Queue* routing: the turns start from the first output.
- A large study no longer says that a team's setting changes nothing when some of its scenarios use it; the count of loads in the model is right with a stopped origin or destination.
- The means that a study exports leave out the runs in which a metric has no value, as those of its answer did. Both now say of how many runs a mean is when some are missing: a warning in
  the answer, a column in the Excel sheet of the scenarios.
- Failures by busy time (`basis = BusyTime`) of the members of a team count while they travel, load and hold too: a vehicle, never in process, did not fail.
- A new model's card takes the name of the account, not its e-mail address, as the author.
- In a formula, `stat('Ana', 'utilization')` of a member of a team was its time in process alone, 0 for one that carries: it is its time at work, as in the results; and
  `team('T', 'state:X')` reads a state. A model started again gives the same run when an element has several inputs.
- The settings of a planner (`longestWait`, `batchPeriod`, `planLatency`, its parameters) of a team in a scene are kept when it does not use one, so a study that
  turns it on finds them.
- **Collecting on the way** (`maxDetour`): a vehicle that delivers a round may take more loads at its stops, wherever they wait, as long as the round gets no
  more than that longer in all; 0 = only what is on its way. Off by default.
- **Formulas in a team's request order**: `|priority * 10 + age desc`, written in place or as a named order, over the request's fields, its load, the element
  that asks and its destination.
- **A place to take items from** (`pickupLocation`, any element but a storage): when carriers take its items from another place than where they bring them.
- **A team member can move an object of the scene** (`members[i].view`), such as a lift's carriage; and a vehicle whose model has places for its loads
  (`Place_1`, `Place_2`…) carries each load on its own.
- **Planners that make rounds**: a planner may decide which loads go together, on which vehicle and in what order it stops. `SavingsRounds` is
  included (*Assignment* = Batch, *Planner* = `SavingsRounds`); in Python, `reads=["rounds"]` and `Round`, with an exact example, `milp_rounds.py`. Every
  planner is now told *Not Before* (`task.not_before`). Guide: `Assets/Docs/Planners.md`.
- **An example of rounds** (pack *Roads*, `Shop_Rounds`): one warehouse, fifteen shops and four lorries on an invented region, with one order per trip, the
  simple rule and the planner as scenarios to compare.
- **A panel line from its list of stations** (Shipbuilding): the *Panel Line* template is now one object with the panel's size and its stations — plate
  joining, marking and cutting, stiffener mounting and welding, web mounting, or an open bed — each with its length, portals and heads. Add, remove or move a
  row and the line is made again: stations, rollers, portals, heads and connections; what you changed in a station that stays is
  kept. Each station is an ordinary Multi-Server whose time follows from the metres of the panel, the speed and the number of heads. A placed line of the
  earlier template is left as it is.
- **One uniform for the shipyard's people** (Shipbuilding): fitters, welders and outfitters wear blue work clothes with long sleeves,
  gloves, reflective bands and *SimuLean* on the back; the hard hat's colour and the gear tell the trade. A welder's visor comes
  down while the welder works and goes up again to walk. Painters stay in white, with gloves.
- **Many alike from a table** (`simulean_apply`, operation `each`): one row's operations and a CSV or a list of rows make all the
  stations, reactions, tracks or list items that differ only in names, places and numbers, with holes `${column}` in any
  text. The result is ordinary elements; `validateOnly` shows the first row written out, and `save` keeps the template with
  the model (`simulean_card` lists it). Guide: `docs/agents/topics/series.md`.
- `simulean_apply`: `add`, `add_team` and `set` take several fields at once (`set`), and a list such as a reaction's actions
  whole; new operations `place_model` and `load_table`. Long lists on large scenes are checked and applied much faster.
- `simulean_repeat`: the expressions of a copy read the copy's own elements; before, they went on reading the original's, without
  a word. Texts that still name the original are warnings.
- `simulean_apply` refuses a key its operation does not have; before, a mistyped one was ignored.
- `simulean_connect oneWay=true`: a one-way track between two transport nodes.
- **Agent commands that gave a wrong model without a word**: an empty item of a list keeps its place (a sorter's
  `chuteConditions = ,,a,b`) or is refused in a list of numbers; a straight conveyor made an incline keeps its length, and a
  piece without one is a warning; a lane's length follows its bed at once; `look=None` hides an element's stand-in at once;
  a text set on a sign is drawn at once.
- `simulean_rename`: the expressions that read the element by its name follow the new one.
- `simulean_validate` also tells: a Transfer before outputs that can close after an item chose them, items without a look (and so
  without a length) on conveyors, parts whose look a Combiner destroys before they are taken out, and conveyor legs that end
  above the floor. The columns of a source's data table are no longer taken for labels that nothing sets.
- **Conveyors that do not meet are told**: the joint check (`simulean_model section=conveyors`, `simulean_validate`) also warns when
  two connected conveyors stand far apart, or away from the sorter's outlet or infeed point, with the metres: the items jump there in
  no time. `simulean_connect` says whether the way through a joint keeps its length.
- **A pull's condition calculates its right side** (`item.due <= now()`, `item.due >= item.limit + 5`); before, it compared with
  that text and never matched, without a word. A text with a call in it goes in quotes (`'now()'`).
- `simulean_remove` with several objects removes all or none, and the numbers in their names count the objects of before the call.
- `simulean_models action=discard`: the open model back to its last save.
- `simulean_apply` no longer warns of an element that a later operation makes, nor expressions of a sorter's own parts. The notice
  "has no parking" is not given to a team whose members each return to a home node of their own.
- **A part moves in metres** (*Animate Part*, Translate), whatever the scale of what it is under; before, a part under a
  Queue moved a few centimetres instead of metres.
- `simulean_validate` also tells: a Storage whose loads nothing sends to its next element, and a reaction that shows, hides or
  moves a part its element does not have (or names another element, which it does not use).
- **A cross-belt sorter rejects every item with `nodest` = 1**, whatever its `route`; before, one whose route named a chute took that chute
  when it passed it first. Results change where items carry both labels.
- A reaction on a cross-belt sorter is refused by the sorter's name, with what to listen to instead.
- **Metric paths that say how they are written**: a KPI's bare name, `team:X.traffic.…` and a sorter's name are answered with the
  path to write. The `last_entry` of an element nothing entered is empty, no longer an error.
- `simulean_load_table` loads a Data Table too; a library model misspelt or without its folder is suggested; a Transfer whose
  end is taken says from which angle a lane meets its side.
- `simulean_move y=` sets an object's height. A new editor's empty scene no longer blocks `simulean_models`. The first
  change of an example opened without `maintain=true` is warned, not only its save.
- Signs of different colours each keep their own; before, every board took the colour of the first.
- A *Probability* routing without a weight above 0 is a warning that names the element; before, its items never left and nothing said so.
- Imported roads: the lesser classes are painted in blues, which show on an aerial photo and on a street map (they were greys).
- **Breaking: the pieces of the earlier cross-belt sorter are removed** (its straight, filler, curve and chute models, and the
  *Carrier Chain View* that moved their carriers): the sorter is now one object that draws itself. A scene with the 1.5
  *Cross-Belt Sorter* preset keeps its elements but shows no deck, chutes or carriers: place the preset again to see them.
- **A cross-belt sorter from its size** (Warehousing; scenes, model files and studies): the element type `CrossBeltSorter` takes the
  length of the straights, the radius of the turns, the carriers' pitch and speed and where the chutes are, and the model
  gets its ring and chutes. Every setting is a study factor of the one sorter, and a chute holds the items that fit in its
  length. The *Cross-Belt Sorter* preset places it as one object with its infeed belt; its deck, carriers and chutes are
  drawn from the settings, and a click on a chute opens that chute. An outlet may have no chute (length 0): its items go
  from the carrier straight into the next element, or round again when that one is full. *Carrier* draws belts, trays that
  tip at their outlet, or the plates of a baggage carousel. The **Fulfilment Centre** showcase uses it: the same
  orders, lines and utilisations as before; its reject chute is now called `Sorter_Reject`.
- **`CrossBeltSorter.AddTo` (models built in code):** chutes are always slides of a length (`ChuteLength`, `RejectLength`)
  instead of fixed times with a capacity (`ChuteTime`, `ChuteCapacity`, removed); `Exits` and `Connect` replace `Chutes` and
  `RejectChute`. **Breaking** for code that used them.
- **A planner of your own can decide the work of a team.** A Resource Team in batches takes a *Planner*: a heuristic or
  an optimisation model, written as a C# class or as a program of your computer — Python with any solver — that sees the
  waiting tasks and when each member will be free, and answers who does what. `Tools/Planner` has the Python package,
  examples (two of them a MILP) and one to start from; the SimuLean window (Settings ▸ *Planners*) creates it where you say,
  registers a program and tests it (guide: `Assets/Docs/Planners.md`). A model only names it, so opening somebody else's model never starts
  a program you did not register. `team:<Team>.planner` is a study factor, to compare it with the team's own rules. The
  results count its plans and the tasks given outside them, and say which planner each run used and how long it took;
  `simulean_diagnose` marks the work a planner leaves for later. A planner that asks for it is also told of work
  before it is ready (a job under way, a load a crane is bringing), and can send a vehicle to wait where it will be;
  it may ask for the planned stops and the battery of each member too, and for the network with its traffic: where every
  vehicle is and which way it goes, how long they wait lately for each track, closed crossings and zones. It can then choose
  the way of each vehicle, and change it on the move; an example in Python does, to keep
  clear of jams. *Plan Latency* and *Announcement Error* put a price on the
  time a plan takes and on wrong information.
- **Speed limits on the tracks of a network, and the fastest way.** A track has a *Max Speed*, or takes that of its class
  (*Profiles* of the Transport Network: a kind of road, a slow zone), and vehicles and people that travel by the network go no faster on
  it. *Route By* = Time (a team) takes the way of least time instead of the shortest, empty and loaded each at its own
  speed. `network:<class>.speedFactor` is a study factor: the same day with the roads a fifth slower. Without limits nothing changes.
- **A network from a map.** `RoadImport` makes the network of a model from the roads and places of a GeoJSON or OpenStreetMap
  file: real lengths, one-way streets, a speed per class of road, each place joined to its road, and a report of what was left
  out. The model keeps the network and runs without the map. *Tools ▸ SimuLean ▸ Import Roads from a Map*, `simulean_import_roads` or code
  (guide: `Assets/Docs/Road_Networks.md`). The *Network Floor Markings* can paint each class of road in its colour.
- **Road Deliveries, a template.** A depot, three customers, four lorries and a network of a motorway, main roads and streets, wired and
  ready to run. A team can be of the `lorry` kind, or `map lorry`: the same drawn small, for the roads of a map.
- **Roads, a pack** of the Library: *Lorries* and *Map Lorries*, a *Road Network* with the classes of road and their limits, *Road Deliveries* and the example `Road_Map`, deliveries on the roads of an invented map file.
- **Europe Stores, an example** of the *Roads* pack: twelve lorries between the stores of twelve cities on the main roads of Europe, over a map of its
  countries (Natural Earth, public domain), each order promised in two days. The simple rules, the batch and a planner in Python compared on the same orders
  (`Assets/Docs/Planners.md`).
- **The import of roads looks first and asks.** A layer of your own calls its roads by other names and has holes: *Import Roads from a
  Map* (and `simulean_import_roads`) shows what the data do not say — which property is the class or the limit, the speed of each class,
  what a direction code means, roads that end or cross without a common point — and what it would assume. Nothing is
  imported until you agree or answer, and the answers are kept with the roads. Two files may name things differently.
- **Download the roads of an area.** From a server you choose and turn on once, after reading its owner's rule: OpenStreetMap
  servers, or any service that answers GeoJSON for a rectangle. None is on by default. The file is kept beside the model with
  its origin and licence (`simulean_download_roads`).
- **Buildings of the map, and a finer map where it matters.** The buildings round the places of a road network are raised as simple volumes, from
  OpenStreetMap or a file of yours; it asks the height of those whose data do not say it, and how many it draws is bounded so the editor stays light.
  Over the map of the whole, sharper pictures can lie only round the places. *Import Roads from a Map ▸ The Buildings round the Places*,
  `simulean_map_buildings`, `simulean_map_picture around=1`. The heights the map does not say are yours to give, by kind of building, with some variation.
- **The map under the roads.** An aerial photo or a street map lies under the imported roads, in its place and at their scale: from a map
  server you turn on (the official ones of Spain come ready, any other can be added) or a picture of your own. *Import Roads from a Map ▸
  The Map under the Roads*, `simulean_map_picture`. The *Floor Plan Underlay* can show any picture with its own colours, and in the editor
  without Play.
- **Vehicle Ways** (*Visuals*): in a run, the way each vehicle under traffic control has ahead, in its own colour on the
  floor. Off by default; key Y.
- **Due times for transports and jobs** (*Due Time*, `transportBy.dueTime` / `processBy.dueTime`): the team reports how much of
  its work ends late and by how much, a request order can serve first what is due first (`|dueTime`), and a planner is
  told it.
- **Fix: a vehicle that tried another way and kept its own could hide a deadlock.** Sent to another place, or looking for a way
  round a closed crossing, while it waited for a full track or node, it was left as if it waited for the way it had only tried: with
  crossings on the network a deadlock was not seen, and the vehicles in it stood for ever. What it waits for (room, a zone, a
  crossing) is right again after the try too.
- **Fix: a study can compare choice rules with different parameters.** When the model's own rule had a parameter, every scenario
  with another routing, release, dispatch or assignment rule failed with *has no parameter*, and so did a team's rule against a
  plain request order. Each rule now takes the parameters it has; a misspelt one is still an error. A rule with a parameter of the same name as
  one of the model's rule ran in a study with that rule's initial value: it keeps its own now, in a comparison of named scenarios too, which can change such a study.
- **Fix: a vehicle that goes round a closed crossing takes the time of the tracks it drives.** Where a track of its new
  way was longer than the way it avoided between the same two places, the vehicle drove it in the time of the short one, and
  that distance was counted. Only models whose teams re-route at crossings and have such a track give other results.
- **The Shipbuilding pack's steel fits together.** Plates, panels, sub-blocks and the block are cut from one set of frames,
  with new plain panels and an unoutfitted block; two new work bays fit panels and flat blocks; the cutting table's bed is
  empty and long enough for its plates; far away, racks and plate stacks no longer lose their shape. *Shipyard Block
  Workshop* uses them: panels get their stiffeners and the block its pipes at the station that fits them, and the cutting
  portal moves while it cuts. *Plate Cutting*, *Profile Rack* and *Panel Line* show the pack's own models.
- **A spreader beam for hall cranes** (Shipbuilding): the team's *Crane Finish* replaces the bare hook with a beam on four
  slings, which reach the lugs of the panel, sub-block or block it lifts. The crane and its times are the same. The
  shipyard example uses it, and has lost the old columns that stood in the cranes' way.
- **Fix: the hall crane's hook, ropes, pendant, drum and wheels were drawn turned a quarter**, about 2 m from where they work;
  a load now hangs under the ropes. It no longer says "10 t": it lifts whatever the model asks.
- **Clearer icons for the Shipbuilding stations** in the Library, with their present models.
- **Breaking: the Shipbuilding pack has one reference ship and fewer pieces.** Its blocks are the double bottom of the shipyard
  example (14.4 × 12 × 1.8 m) and a new side block made to meet it (14.4 × 6 × 7.2 m), which replace the two earlier blocks of
  other sizes. One item prefab per kind of piece: `Panel`, `SubBlock`, `Block`, `SteelPlate` and `PlateKit` replace the seven
  `Stage…` prefabs and `MaterialKit`. A *Parametric Block Look* also reads the item's `stage` label (`plain`, `outfitted`…), so a
  station that sets it changes the look, and an item with a `tag` label shows that text. The stations stand on one bay for
  blocks (`BlockWorkspace_FlatBlock`) instead of the larger `BlockWorkspace`. In a scene that used a removed prefab or model, pick
  the new one and set the label in the station's *Exit Labels*.
- **A block can be turned on the hull**: the block table's optional `hull_turn` column (degrees), for a side block on the other side.
  The docks read it, and so does a sink that keeps its items (*Position Labels* takes an optional fourth label).
- **Fix: the blocks of the *Block Process* are drawn as what they are** (kind and size), not all as the default block: a block order now carries both.
  A project that already has the `sample_hull` table keeps it; delete the table to get the new sample ship.
- **Fix: an item kept a reaction's colour only until a label changed its model**; the new model now takes the colour too.
- **Fix: a ship block was drawn lower than its depth.** Lugs and pipes on top counted as part of its height; a
  *Parametric Block Look* variant now has a *Nominal Size* for the piece itself.
- **The two hospital showcases have a camera tour.** *Emergency Department* and *Surgical Block* carry a Recorder and the
  showcase look, ready to record; a patient's triage colour is now that of the pyjamas, not of the whole person. The
  tours of *AMR Warehouse* and *Container Terminal* have clearer angles.
- **Fix: vehicles could lock each other for good at a level crossing.** A crane stood on the crossing until its vehicle came, and that one was held up by another
  that waited for the crossing to open. Once nothing on the floor moves by itself any more, a vehicle of a team that takes another way at a closed crossing
  (*Reroute Retry* above 0) now takes it. In `Container_Terminal` one call in thirty changes: 29.2 moves per crane hour instead of 11.4.
- **Fix: a floor zone could vanish under a wide floor from some camera angles.** Zones are painted by height, the lower
  first.
- **A new pack, *Airport*.** Its first pieces for a departures baggage hall: *Check-In Desk*, *Baggage Screening Machine*
  (a conveyor that takes a bag every 1.60 m; its lamp turns red for the 20 % it marks for another look) and *Baggage Tractors*, with
  models of a covered baggage cart, four bags in six colours and two parked aircraft.
- **A run's warnings go with its figures, with how often each happened.** The exports (Excel, CSV, JSON, SQLite) have a table `warnings`: the run, the text and
  the items or draws it concerns; the commands' answers say it too. An item's unknown place at an element is told once, as the message says.
- **More checks say what they found, or what they did not look at.**
  - *Layouts:* a study tells when a factor replaces the value that a layout sets, and `simulean_validate` looks at each layout in the scene (a machine walled in
    is an error, one object on another a warning). A belt that turns is measured along its bed, no longer by the rectangle around it.
  - *Studies:* the checks of a team (traffic control, homes, parking, turn time) read each scenario's values: a setting varied as a factor lost them.
  - *Planners:* a *Longest Wait* that sends one task in five outside the plan is told, in both units, and so is a planner that takes one load per trip in a team that carries several.
  - *Roads:* warned about: a team that drives a map's drawing in straight lines instead of its roads (also when only its home is on the map), a speed factor above 2 (80 for 0.8), and a map that lies elsewhere than the
    one before it, naming exchanged latitude and longitude. **Refused:** a study of a road class's *Max Speed* when every road has a limit of its own; if only some have,
    it says how many. Discarding a model's changes names the roads that do not come back.
  - *Views:* vehicles drawn through each other are found, and a load that sticks out of its cart; people hidden by a label, or drawn at work away from their station, are no longer passed; a belt is checked where it meets a machine that moves its items
    (the screening machine), and the connections not looked at are named.
  - *Routing:* warned about: an exit that never gets an item because one before it takes them all (a sink connected first), an element whose items have no way out, and one that leads on
    and that nothing feeds; a list that nobody pulls from, and one that nobody fills. A queue kept as a stock beside other exits is only noted, and warned about once it is full.
  - *Moving:* a machine moved without its location node, in a list of edits or in a layout, is told: the teams still go to the node. A distance corrected in the same list is no longer said to be the old one. `simulean_apply` also passes on what a repeat says of its copies.
- **Fix: a run that ends when nothing is left went on after its last delivery** until the longest wait of a planned team rang, and everything averaged over time came
  out low. The same happened with the longest wait of a milk run's train, the timeout of a reaction that waits and the patience of a vehicle in traffic.
  In `Shop_Rounds` the lorries at work with the planner go from 2.4 to 3.0; deliveries, kilometres and late orders are the same.
- **Fix: a reaction to a time (*Every*, *At Time*, *At Times*) that is switched off** kept a run going that ends when nothing is left, and what is averaged over time came
  out low.
- **Fix: more times kept a run going that ends when nothing is left**, with the last item long gone: the jam time of a photo-eye that cleared, the rest of a team's fill wait
  after it left full, and the rows of a source's table that bring nothing (a quantity of 0, or rounded to 0 by the demand factor).
- **Fix: a run that ends when nothing is left did not end** at its last delivery, or only at the horizon, with a *Paced Line* (it goes on indexing when empty), a *Resequencing Bank* with
  a longest wait, a *Milk Run* that departs on schedule when ready, a longest wait to pull from a list, or a load taken out of a storage before its minimum dwell; what is averaged over time
  came out low. A run to its horizon gives the same figures as before. A longest wait to pull that a reaction listens to is still waited for, unless the reaction is off.
- **Fix: a storage that publishes its stock to a list, with no team to carry its loads, stopped every run** with an error (*Index was out of range*).
- **Fix: two waits that were over still counted.** **Results change** in models with these cases:
  - a *Resequencing Bank* with a longest wait and a stop that lets the work in hand finish (a shift, for one): the stop waited for the end of the longest wait of an item
    that had already left, and the bank refused items meanwhile; now it waits only for the items still at a front;
  - a load that goes back into a storage that releases its loads after a minimum dwell: it was released by the dwell of its earlier stay, too soon; now by its own.
- **Fix: a result kept in the project lost its time unit**: exported again, a model in minutes said seconds. One kept by an earlier version says `unknown`.
- **Fix: what was asked for is in the answer.** `simulean_model object=<node>` gives that node, its tracks and who is there instead of the first forty of the
  network; `section=layout objects=` takes paths, and the walls and columns of the building; a wall says that its place is its start, and where it ends.
- **Fix: `simulean_diagnose` of a run that stops with an error** answered only the error: now also the state the run left.
- **Fix: keys shown without how they are used.** `simulean_params` gives a team's catalog keys with their values; `plannerParameters.<name>` in `simulean_set`, and one
  number of a list as a study's factor, say how each is written.
- **Fix: comparing with a layout.** `compareTo` takes a layout's name when one scenario runs it, whatever the scenario is called, and refuses a number that is also another's position; a large study answered as a table keeps its paired differences; `compareTo`
  without a named metric is told; and a kept result says what each of its layouts changes.
- **Fix: a result of an Experimenter run by a command** was dated in the year 1, and said one replication when its scenarios had more.
- **Fix: `x: 0, z: 0` in `simulean_apply`** places a team, list, downtime or reaction at the origin instead of beside the model; the single commands say how to get there.
- **Fix: `simulean_run_status`** gives the total of runs from the start, not "0 of 0".
- **Fix: `simulean_repeat names=` without `{i}`** says what to write instead, for a single copy too.
- **Fix: pictures in Play.** `simulean_capture screen=true` keeps the Game view's proportions instead of stretching it, and a picture of a team frames its members where they are.
- **Fix: the lanes of a split conveyor** kept lengths such as 5.600098: rounded to a tenth of a millimetre.
- **`simulean_models action=delete`** moves to the system's trash a model that the commands themselves made in this editor session (`new`, `duplicate`, `copy_example`). It refuses
  any other, and one that is open, that somebody else changed or put a file in, or that another model uses; in doubt whose the changes are, it refuses.
  Changes made by hand count as somebody's also when not saved, in an asset of the model's folder and in Play; what commands alone made and edited can be deleted.
- **`simulean_models action=list` is short**: the name and the first sentence of each example and model; `detail=full` gives the whole.
- **Fix: a copied example read the example's own table files**, not its copies of them; so did a duplicated model, and a renamed one looked for them under its old name;
  also in a folder with accents in its name.
- **Layouts**: opening one with another open and unchanged puts it in its place; a save names the decoration that stood beside an element the layout moves and stays behind, and
  the element it stands beside now;
  the edits being added to a layout are numbered as given in the errors; deleting the last layout leaves no empty folders.
- **`simulean_results action=delete`** also takes a run's file or a chart written to any folder of the project, when it was new and nobody changed it since, and the rows
  that an export with `sqlite` leaves in the project database (the export now says where they stay). A set that was kept stays when its rows go, and
  what is exported outside the commands is not theirs to delete.
- **Fix: a file with spaces or signs in its column names**, such as SimuLean's own Excel export, could not be imported into the project database.
- **Fix: the metadata of an export gave the engine's version as 0.0.0.0**: it is the release's, with a note when the engine or the choice rules differ from the release's.
- **Fix: the statistics of a team closed by themselves** a moment after they were opened, and the members under its row were not listed.
- **The selection drawer speaks the model's words**: the type as in the Library, a part of a sorter under the sorter's name, a load by its name, where an
  item waits (where it went last: a bag packed in a tray and sent on is no longer said to be in the packing station). A Sink shows what it received, the time in the system and for how long it was stopped, no content nor utilisation. Times are in the clock's unit: the inspector's own label for it is gone.
- **`simulean_hud_interact` gives the drawer's rows as text** (`drawerShows`) and opens its tabs (`action=tab`); `item@<sorter>` finds an item on any part of its loop.
- **`simulean_rule_show` says what an included planner is for**, and that one that makes rounds needs the team's *Capacity*.
- **A raised conveyor with bends or slopes stands on pairs of legs**, with the floor free between them, and the lines of the Help menu no longer overlap when they are long.
- **Fix: the notes of `simulean_diagnose` wrote decimal commas** on a computer set to a language that uses them.
- **Two examples**: `Airport_Baggage` calls the bags of its KPI *Bags in (with transfers)*, and the first view of `Shop_Rounds` leaves its shops clear of the KPI tiles.
- **The guides say** where a Conveyor's position is (its exit), how to add a photo-eye, that a command drops an argument it does not have, and when the team's
  batch and `OptimalAssignment` differ.
- **Importing roads names the points it leaves out** for lacking the tag of the places, says when an `.osm` read without a tag, or with one that nothing in it has, has shops or amenities, and how to ask for them;
  the import window takes a tag for each file, and in `simulean_import_roads` that of one file goes before the `tag` of all; a file that was given none keeps having none when another `tag` comes.
- **Another map on the same network says what changed** (`changes`): the places that moved, the kilometres of each class of road before and after, and the class limits that change. A place keeps the height it was given. The elements on a
  place are not moved with it, as the texts said: a warning names those left away from it.
- **A place too far from the roads** is refused with what to do about it, and the reach that would take it.
- **`simulean_map_buildings`** calls `buildingsOfEachKind` what was `kinds`, and `simulean_map_picture` gives the right argument to make the map paler.
- **A preset of several parts is one thing by its name.** `simulean_add_element name=L9` gives the name to its parts (*L9 Machine*, *L9 Clear Bags*) wherever it is read: expressions, messages, lists, teams and their
  members, places and the parts of a sorter; `simulean_move`, `simulean_rename`, `simulean_remove` and `simulean_repeat`, alone, in a list of edits or in a layout, take the group by it. A text that says only the group's
  name is left and warned, since it may be a label's value; turning a group tells the rails and axis speeds that do not turn with it. **Names key the random numbers: a preset placed
  with a name from now on draws others than before, and its parts are no longer found by the preset's own names** (a saved list of edits or layout that places one with a name and then sets its parts is to be corrected). Without a name, and in
  the models already made, nothing changes; a group placed before is not marked as one, and its parts are moved or removed by their names.
- **Fix: renaming a sorter left the expressions that read its ring and chutes** with the names they had.
- **A traveller of the Airport pack has their cases beside them**, not over the head: what a Combiner joins to one (*Attach*) stands on the floor at their side. The recipes tell it, and how to draw a train's carts empty.
- **A study may vary the type of a distribution and the keys of its types together** (`M2.delayStrategy.strategyType=Triangular|Uniform;M2.delayStrategy.uniformMin=2;M2.delayStrategy.uniformMax=5|6`), of every time of an
  element, a team or a downtime, in studies, optimisations, the Experimenter, the Optimizer and the scenarios of the HUD. A key that a scenario's type does not use is `n/a` there and is not run once per level; a type that
  lacks a number is told before the run with its name, and a key of none of the types tried is refused.
  Scenarios given one by one may give every value: one that their type does not use is told and becomes `n/a`. A design over types runs, with a warning of the effects it mixes. A time given by a formula may be varied to a
  distribution with its numbers. A lever on the type offers the types that the model has the numbers of, and says which it leaves out. The Optimizer takes the *Types to try*.
- **A team's plan can be seen**: its drawer in the HUD names the planner and shows what each member does next by the last plan, when it was made and how many orders it keeps for later, and `simulean_diagnose` gives the same (`planner.lastPlan`). An answer of no plan
  is told too. The drawer of a load that the planner keeps for later says so, and that of any waiting load of such a team when its destination opens.
- **The run and the checks tell more of what misled**: loads that a milk run left undelivered when nothing more will happen, loads without the label that their team's order reads, texts compared with a number letter by
  letter in a list's condition, texts left out of the statistics of a list's field, and speed limits above 250 km/h.
- **Fix: the work in progress of the HUD left out the loads aboard vehicles and trains.** No result changes.
- **Fix: the pathway arrows of a clinic placed in a scene with other elements** followed the connections of those too, and were drawn away from their place.
- **Fix for agents:** a capture of a model that cannot be built says why at once, and `simulean_models action=copy_example` takes `newName`.
- **Fix: reading the results of a run twice, or while it ran, changed the last digit of some deviations** (`tis_std` and those of the tallies). The values of a first
  reading are the same as before.
- **Fix: with *Stop When Empty*, a run ended as finished when the vehicles or operators that its loads waited for went off shift.** It goes on at their next shift, and says that it
  stalled when they never come back. Models with shifts that stopped too early give other results, with all their loads. Kits left over that no assembly will take are still a
  finished run.

## 1.5.1 — 2026-12-22

- **An example says which packs it needs, and offers them before it opens.** Five of the seven showcases take their 3D
  models from a sector pack; opened without it they showed holes and a row of *Missing Prefab* warnings. The Models tab
  now greys such an example and names the pack with its size; *Install…* asks, installs what is missing and opens it (or
  opens it without). Your copy of an example asks the same. For agents, `simulean_packs` gives each example's `needs`,
  `simulean_models` its `missingPacks`, and copying one warns.
- **Choose which showcases to see.** *Library ▸ Pack content ▸ Showcases ▸ Choose…* (also in the Models tab) lists the
  showcases with the pack and the megabytes each needs: tick some and their packs are installed together, each once,
  with a report of how each ended.
- **The runner's state, with a button to get it.** The Experimenter, the Optimizer and *Settings* say whether the runner
  is ready, missing or on its way, and *Download* fetches it before the first study, which otherwise runs in the editor
  while it downloads.
- **Fix: four test scenes were listed among the examples.** The *Tests* group of the *Showcases* pack held checks of the
  development; a release can no longer include them.
- **Fix: a pack's install could stop with *Access to the path … is denied*.** Windows refuses to move a folder while
  another program, such as a virus scanner, reads the files just unpacked: the install now waits for it, and copies the
  folder if the file stays in use.
- **The README's warehouse GIF is recorded again**: the inbound pallet truck goes round the robot field's fence.

## 1.5.0 — 2026-12-22

- **Breaking change — the content packs are installed from the release.** The repository's tree is the core: the
  models, prefabs and example scenes of *Automotive*, *Healthcare*, *Shipbuilding*, *Ports*, the *Continuous* module
  and the *Showcases* are attached to each release as `SimuLean-<Pack>-<version>.unitypackage`. The SimuLean window
  lists every pack with its state (*Library ▸ Pack content*: installed, not installed, update available) and installs,
  updates or removes it: *Install* downloads the archive of the project's own version, checks its size and SHA-256
  against the table the core ships with, and only then imports it into `Assets/SimuLean.Packs/<Pack>/` (*Install from
  file…* for an archive downloaded by hand). Nothing is downloaded unless you ask; a failed or refused download leaves
  the project as it was and says why. A pack that is not installed shows its presets greyed — a click offers the
  install instead of placing a preset without its model — and its example scenes as not installed; the *GameObject ▸
  SimuLean* menu has *Install the <Pack> Pack…* in place of its presets; its element types still place and run. A
  later release asks for a pack again only when the pack itself changed (*installed 1.4.0 (unchanged in 1.5.0)*). **What to do:** after cloning or updating, install the packs whose examples or models you use.
- **Downloads say how far they are and how they end.** A pack's install shows the megabytes received in its progress
  bar and closes with a message that the pack is installed. The runner's first-use download (or build) is a task of
  the editor's progress list (the status bar's indicator, *Window ▸ General ▸ Progress*) with the megabytes received,
  and its outcome is shown in the Scene view as well as in the Console.
- **Fix: the Hierarchy badges are drawn again.** Unity 6.6's Hierarchy window did not show them: each SimuLean
  object's library name at the right of its row (*Multi-Server* for a "CNC" object) and, in Play, the dot with the
  element's state are back (*Tools ▸ SimuLean ▸ Hierarchy Badges* hides them).
- **`simulean_packs`** lists the content packs with their state, version, size and example scenes, and installs
  (`action=install pack=…`, optionally `path=` a folder, a file or a `file://` address) or removes one.
  `simulean_types` marks a pack that is not installed and `simulean_add_element` refuses its presets with the command
  that installs it.
- **Continuous is a pack of the Library.** The module's elements and presets are the *Continuous* pack (always shown,
  like Core: only the sector packs can be hidden) under the ordinary roles — *Flow Source* / *Flow
  Sink* with the arrivals, *Tank* with storage, *Flow Split* / *Flow Merge* with the queues, the others with the
  stations — instead of a section of Core. Its presets keep their names; their menu paths are now
  `GameObject/SimuLean/Continuous/<Role>/…`. The process-equipment models and the *Dairy line* example moved to
  `Assets/SimuLean.Packs/Continuous/` (same GUIDs: scenes that use them are unchanged).
- **A preset says which pack it needs.** A preset that places an element of another optional pack (the Automotive
  *Final Assembly Line*, *Part Sequencer*, *Selectivity Bank* and *Colour Bank* use Manufacturing elements) declares
  it and is listed only while that pack is in the project.
- **People stand, sit and lie upright again.** Every person leaned back about 13° standing (16° seated) with the
  arms turned out, and patients lying on a bed sank their heads into it: the people clips were retargeted from a posed
  frame instead of the rest they are keyed from. The operator, patient and porter prefabs now hold the operator look's
  rest; no scene needs changing.
- **No footfall map left drawn in the editor.** A footfall map painted outside Play (by a test) could leave its quad,
  hidden and never saved, drawn in every scene opened afterwards; the editor now removes such leftovers after a
  reload and when a scene opens.
- **Patients on waiting chairs face out of the seat.** The Healthcare pack's beam seating had its seat place unturned,
  so seated patients looked along the row; the seat now faces the chair's front (every scene with waiting chairs).
- **Showcase scenes tidied.** *Emergency Department*: an ambulance waiting to leave stays on its bay, the ambulance
  crews' idle stretchers are spaced along the yard wall, and a patient leaving the CT is put back on their bed beside
  the scanner, not inside it. *Fulfilment Centre*: the pallet trucks enter the staging aisles from the south and back
  out, instead of driving north through the pallet rows. *AMR Warehouse*: the inbound crew has its own path round the
  robot field's fence and sets the cartons down from behind the replenishment stations (the `amr_warehouse` reference
  model follows it).
- **A Combiner's main items in their own places.** `slotLabel` with `workNodes`, as on Queue, Delay and Multi-Server: a
  main item waiting for its components is drawn, worked on and collected at the work node its label names. In the
  *Emergency Department* the patients waiting for a ward bed now lie in their bays; they were drawn in a row that ran
  through the CT room.
- **New shipyard showcase: *Shipyard Block Workshop*.** One double-bottom block built from 39 plates in three halls:
  CNC cutting, the panel line, part fitting and welding, sub-blocks with their pre-outfitting and inspection, and the
  block's assembly, welding, outfitting and control, 390.6 h in all. Its 108 work orders are data tables, the crews
  (cutters, welders, fitters, pipefitters, inspectors) are shared between stations, and AGVs, bridge cranes, a gantry
  and an SPMT move the steel. It replaces *Shipyard Library* in the *Showcases* pack. The *Shipbuilding* pack gains its
  models: the steel of a block at every stage (item prefabs `StagePlate`, `StagePanel`, `StagePart`, `StageSubBlock`,
  `StageBlock`, `MaterialKit`, chosen by the item's `kind` label) and shop equipment (plasma cutting table, welding
  set, racks, screens, fume extractor).
- **Combiner view: a complete set waiting for its crew stays in place.** The last part to arrive was left where its
  carrier set it down until the process started. With *On Load*, the parts of an input with a *Component Entry* that the
  process uses up (a kit) now wait at that entry, beside the parts laid out. Views only: results are unchanged.
- **An item's name no longer counts in its size.** The text of an *Item Label View* made the item look wider and higher
  than its model, so a combiner could lay its parts across the load and stacks could stand too high.
- **The healthcare example is now called *Walk-In Clinic*** (it was *Hospital Emergency*: a reception and two
  consultation boxes; the emergency department is the *Emergency Department* showcase). Same scene, same GUID.
- **The deadlock check looks only at the robots' own network.** `simulean_validate` no longer warns about two-way paths
  that a team avoiding deadlocks cannot reach (people walking on paths of their own).
- **The sector content lies in pack folders.** The models, member and item prefabs and example scenes of *Automotive*,
  *Shipbuilding*, *Ports* and *Healthcare*, and the showcase scenes (*Showcases*), moved from the core's folders to
  `Assets/SimuLean.Packs/<Pack>/` (`Art/Models/`, `Prefabs/`, `Scenes/`). Every asset kept its GUID, so scenes and
  prefabs that use them are unchanged; a path written by hand (a script, a document) needs the new folder, e.g.
  `Assets/SimuLean.Packs/Showcases/Scenes/Emergency_Department.unity`. The project compiles and passes its tests
  without the packs folder (`Tools/Packs/core-only-run.ps1`); a pack's presets are then listed without their models.
- **Breaking change — Library: one order for everything, and the *Warehousing* pack is now *Intralogistics*.** Every entry has one pack
  and one role, and the role is its section — *Arrivals & exits*, *Queues & conveyors*, *Stations*, *Storage*,
  *Resources & paths*, *Templates* (several elements placed together), *Visuals* under **Elements**; *Lists*,
  *Downtimes*, *Logic*, *Data*, *Analysis* under **Tools** — the same in the core and in each pack, and the same
  folders in the *GameObject ▸ SimuLean* menu (`GameObject/SimuLean/[Pack/]Role/Name`). `simulean_types` gives each
  entry's `role`, and `pack=<role>` lists a role across the packs. **What moved or was renamed** (scenes are unchanged:
  objects keep their names and components; a `simulean_add_element type=…` or `simulean_types pack=…` written with an
  old name needs the new one, and a project that showed the *Warehousing* pack switches *Intralogistics* on again).
  **What to do:** replace the old names below in your own scripts, command lists and documents; nothing in a scene:
  - the pack *Warehousing* → *Intralogistics* (`simulean_types pack=Intralogistics`; engine namespace
    `SimuLean.Intralogistics`); it takes line feeding: *Milk Run* (from Core), *Call-Off Point*, *Line-Side Unpacker*
    and *Line-Side Rack* (from Manufacturing), beside *Tugger Train*, *Pick Face* and *Base-Stock Replenisher*;
  - names without parameters in parentheses: *Waiting List (at home)* → *Home Waiting List*, *Report (not face to
    face)* → *Remote Report*, *Drive-In Rack (DIN)* → *Drive-In Rack*, *Steel Beam (IPE)* → *Steel Beam*, *Workshop
    (24 x 18 m with crane)* → *Workshop with Crane*, *Robots (Gripper)* → *Gripper Robots*, *Robots (Vacuum)* →
    *Vacuum Robots*;
  - *Robots (Welding)* and the Shipbuilding *Welding Robots* are one Core preset, *Welding Robots*;
  - told apart: *Goods-to-Person Picking Station* → *Pod Picking Station*, *G2P Station* → *Tote Picking Station*;
    *Diagnostic Test (hospital)* → *Diagnostic Test Room*, *Home Diagnostic Test* → *Home Test Pathway*; *Healthcare
    Dashboard* → *Patient Dashboard*;
  - teams in the plural: *Hall Cranes*, *Goliath Cranes*, *Level-Luffing Cranes*, *STS Cranes*, *Welding Gantries*,
    *Body Store Cranes*;
  - sections: the hospital porters are in *Healthcare*, the hospital rooms and pathways, the workplaces, *Block
    Process*, *Panel Line* and *Truck Gate* are *Templates*, *Quay Sequence* and *Patient Dashboard* are tools, the
    *Dashboard* and *Travel Calibration* are also under Tools ▸ *Analysis*, and the building kit is under *Visuals*.
- **Library: a variant folds only under a tile of its own pack.** A sector's variant of a core element (the
  Automotive buffers of the *Queue*, for instance) is a tile of its sector instead of an entry folded under the core
  element, so a pack shows everything it holds.

- **A tank with no *Max Out* feeding a tank with no *Max In* no longer creates material.** With nothing limiting the
  flow between them the transfer had an infinite rate: the second tank was filled to its capacity whatever the first
  held, and the first one's content was counted nowhere (version 1 of the solver), or the run stopped with "the flow
  can grow without limit" though there was no loop (version 2, used with a loop, a priority or a shared capacity). The
  first tank now moves what it holds at once, as much as the path and the room in the second allow — also through a
  split, a merge or a bypassed unit, and down a chain of such tanks — counted in both tanks' *flow in* / *flow out*
  and grades (a mixed tank takes the blend of what came, a FIFO tank keeps it as a lot). Models without such a path are
  unchanged: none of the reference models nor the *Dairy Line* example has one, and their results are unchanged.
- **Footfall map: where people walk.** A walk grid now counts who walks on it — per team (or element whose items walk
  by themselves) and per cell of about 1 m (*Footfall Cell Size* on the Walk Grid), the walks that crossed it and the
  mean number of walkers in it. The results carry it as a `footfall` table (a *Footfall* sheet in exports; studies keep
  it for runs that record their timeline), and the new *Footfall Map* (*Visualization*) paints it on the floor in a
  run, green to red, with a legend — switched with key G or from the HUD's *Customize* menu, by passes or mean
  occupancy, for everybody or one walker (one switch for every map of a scene with several walk grids). Only walks
  that take model time count; no result of a model changes. The `Emergency_Department` and `Surgical_Block` scenes
  have one (off at the start). `simulean_capture` takes `views=` as a Recorder shot does: `views='Footfall Map'`
  shows a view for that picture only.
- **People walk naturally and their clothes no longer clip.** The walk (and the carrying and pushing walks) plants each
  foot on the floor and rolls it heel to toe, the knee bending in the swing, the body rising over the standing leg; every
  look plays the clips from its own rest pose, so the female looks and the other bodies keep their feet on the floor
  standing, walking and sitting. The shirt no longer shows through hi-vis vests, tabards, reflective bands and tool belts,
  nor the scrubs through the doctor's coat, whose skirt is now open at the front and follows the legs instead of tearing
  between them. Names, rigs, clips and places are unchanged; results are unchanged.
- **A tank with no *Max Out* that feeds a tank with no *Max In* is warned about.** The first moves what it holds into
  the second at once and then only passes on what it is fed, which is rarely what was meant: the model now says so when
  it is built, naming both tanks (console, a run's notes, `simulean_diagnose`).
- **`simulean_validate` reports what the model warns while it is built and started** (it showed only the study's own
  checks).
- **`simulean_capture` frames a small object closely.** Named objects smaller than a metre were framed with 2 m of
  floor about them and from at least half a metre, so a small part was a speck low in the picture; they now fill it.
  Larger objects and the whole model are framed as before. The capture camera is always a perspective one.
- **An EditMode run started with `simulean_test` survives a recompile.** A domain reload mid-run was reported as
  `aborted` although Unity's runner went on and finished; the run now stays `running` and ends `completed` with all
  its counts. A run Unity dropped without a word no longer leaves `already running` behind.
- **Operating theatres lay the patient on the table from the moment it comes in.** A Combiner now draws its main item
  on its work point while the assembly waits for its resources or is set up, not where the element before drew it, and
  a person posed by the element it went to is no longer stood up again by the one it left. Results are unchanged.
- **Surgical Block and Emergency Department settings.** In the Surgical Block the ICU patients lie in the four ICU beds
  (the beds are the bays' own, hidden under a patient who brings a bed), the surgeons and theatre nurses wait at a staff
  base in the corridor instead of inside theatre T1 (their walks change: a few results move slightly) and the supply
  porter wears hospital clothes. In the Emergency Department the ambulances out on calls are a count on the dispatch
  area instead of being drawn far away, *Bay Release* is a logic step without a workbench, and the CT waiting patients
  wait on their beds along the corridor wall.
- **The view check no longer reports as floating the items an element's label hides** (drawn nowhere on purpose).

- **Staff walk round the walls in the Emergency Department and the Fulfilment Centre.** Both showcases now have a walk
  grid and their staff travel on it (in the department, through the doors and the bays' curtains); the Surgical Block's
  grid was baked again so its doors and curtains open. Their travel times, and so some results, change slightly.
- **Idle staff keep clear of patients.** A team member waiting in the block round its node no longer stands on a bay's
  bed, trolley or visitor's chair.
- **Idle staff wait at their places.** Team members with nothing to do no longer pile up on their home node: they wait at
  the free staff places near it (a staff base, a nurses' station, a desk — seated where the place is a seat) and, when
  none is free, stand in a spaced block clear of the workers; a member who comes to work at a place takes it. Members
  whose look is a library person model without an animator are drawn at their places too. Results are unchanged.
- **The workstation stand-in steps aside.** A Multi-Server, Assembly station or Combiner given its own model, a custom
  one or none no longer shows the generic workstation beside it (the prefabs keep it under a `StandIn` child).
- **People move only when the model says they do.** The views animate what takes model time — a walk, a carry, a
  transfer with a duration — and draw a move the model makes in no time (onto a bed, into a room, out of an ambulance,
  between two places) and a change of pose at once. The former walks in and out of rooms, between places and the beds'
  roll to their parks are custom animations, off by default: *Animate Place Moves* on a person's view, *Animate
  Transfers* on an *Item Carrier*. A bay's own trolley shared by several elements no longer shows under a patient's own
  bed. Results are unchanged.
- **Places face one way by convention.** A person at a place looks along its −Z (an unturned place faces its model's
  front) and lies along its Z, head to +Z; a place that must look elsewhere is turned in the model. The library's models
  follow it, so patients on couches and tables lie the right way round and staff face the bench or bed they serve.
  **Breaking:** the *Item Carrier*'s `patientHead` setting is gone (the convention decides) — nothing to do. A staff
  place of a model of your own that stands behind its bench or beside its bed, unturned, now faces the model's front
  instead of the person served: turn that place node in the model (its −Z towards the person).
- **The view check sees more.** Its people figures add a person lying with nothing under it, lying the wrong way round,
  standing inside furniture, standing in the air, and two carriers on one spot, and its answer gives a `verdict` against
  the limits a showcase meets.
- **Emergency Department and Surgical Block put their patients on beds by the `mobility` label.** The ambulance
  crew takes a patient on a stretcher, a majors patient gets a bed, a surgical patient gets one in pre-op holding and
  walks out of the discharge lounge; in the theatres the patient lies on the operating table. Results are unchanged.
- **Recycles, shared capacity and priorities in continuous lines.** A flow network may now contain loops (a screen's
  rejects sent back to its feed, a second pass): the solver sends as much as the network can take and circulates no
  more than needed; grades mix through the loop (exactly through a single tank or station on it, closely through
  several). A loop with no way out is refused at build time, naming its elements. Flow elements get a *Priority*
  (higher first when they compete for the same material or room) and a *Capacity Group* with its *Group Capacity* (a
  shared limit, such as the steam of two evaporators) and *Group Use* (what each uses of it per unit of its flow, such as
  steam per litre). The most throughput always comes first; a priority or a share only chooses among solutions that give
  it, and neither pushes material round a loop. New reference model `continuous_recycle`. Networks without loops,
  groups or differing priorities give exactly the same results as before.
- **Grades and consumables in continuous lines.** Material can carry a grade: a Flow Source supplies one, or a
  *Campaign* of lots in turn (whole milk, then skimmed…). A Tank keeps grades *Mixed* (agitated: a change-over makes
  off-spec material at its outlet, for exactly the time and quantity of a perfectly mixed vessel, against its *Grade
  Tolerance*) or *Fifo* (plug flow: the new grade arrives at the exact instant); a Flow Station's hold-up is plug flow; a
  Flow Merge blends its inputs or makes a grade of its own (a recipe). A Flow Discharge pours each item's grade (its
  *Grade Label*), a Flow Batcher or Filler writes it on the items (`off-spec` when they mix grades). With grades, flow
  elements report `offspec_quantity`, `offspec_time`, `grade_changes` and `grade:<name>`, and the inspector shows the
  outlet's grade. A Flow Station's *Consumption* (steam, chemicals, energy per unit in) reports `consumed:<name>`. Lines
  without grades give the same results as before.
- **Bottles in the dairy example.** The *Dairy line* example now fills 1 L bottles, which ride a bottle conveyor to a
  packing bench where one packer puts 12 into a tote; the full totes go to Dispatch. Its rates are lower so that one
  packer keeps up, and its card gives the new results. New in the library: a plain 1 L *Bottle* item model, optional
  side guide rails on the procedural conveyor (`guideRails`, off by default: existing conveyors are unchanged) and the
  *Bottle Conveyor* preset in the *Continuous* section (a narrow belt with guide rails).
- **Fix: an assembly's main item on its work point.** A Combiner whose parts were all waiting when its main item came
  drew that item where its source left it for the whole process; it now stands on the work point. Results are
  unchanged.
- **Room presets.** The Library places a whole room already wired: Healthcare *Small* and *Large Waiting Room*
  (12 / 24 seats), *Consultation Box*, *Triage Room*, *Majors Bay Row*, *Resus Bay*, *Imaging Room*, *Operating
  Theatre*, *Pre-op Bay Row*, *Recovery Bay Row* and *Ward Bed Row*; Core *Operator Workstation* and *Inspection
  Bench*. Each brings its element, its library models with their places, its walls and door, a floor zone, its sign
  and the team that serves it: place the rooms and connect the flow.
- **Fix: a finished patient waiting for room downstream keeps its bay.** A Multi-Server drawn by its places no longer
  gives the bay of an item that is blocked to the next one (two patients drawn on one trolley).
- **Walk grid: doors, curtains and two lists.** A walk grid lets people through the hospital wall's door piece and the bays' curtains (library metadata), and takes an *Exclude* list (objects that block nothing) and an *Include* list (objects that block their footprint), set in the inspector or with `simulean_set`; a run bakes again when the lists changed. The inspector and `simulean_validate` report the work places, ways in / out and nodes the grid cannot reach (an error when a team on that grid serves them), and *Use this grid for…* puts the scene's teams on it. With a grid in the scene, items moved in no time are drawn walking round the walls along it (view only: results unchanged).
- **Mobility label for people.** An item label `mobility` = Walk / Wheelchair / Bed / Stretcher gives a person the pack's carrier — seated in a wheelchair, lying on a bed or a stretcher — set at the source or changed by a reaction; the element-level Item Carrier mount is no longer needed for patients. A bay's own trolley now hides by itself while a patient that brought a carrier stands on its slot (the `showOwnCarrier` switch is gone).
- **People take their places by connection alone.** Every service element — Multi-Server, Queue, Delay, the Agenda —
  draws the items it holds at the places of its models: each takes the first free one and keeps it until it leaves
  (seated on a chair row, lying on a couch or a table, a part on a bench), walks in and out by the model's way in / out,
  and those beyond the places stand spaced in front of the element instead of piling up. Staff take the staff places,
  one each, seated at a desk. An element can also use the places of models it does not own (`placeModels`: bay models,
  chair rows). Pose changes are drawn at once at high speed. Results are unchanged.
- **Breaking: the queue's *Seats* layout is gone.** A Queue over chairs seats its people whatever its layout; scenes
  that used *Seats* read it as *Grid*. A Multi-Server's, Queue's or Delay's item position is no longer bound to its
  model's place (its items take the places).

- **Places in the library models.** Where people and items stand at an element is now named the same way in every
  library model: `Place_<Role>_<Pose>_<n>` (roles Occupant, Staff, Companion, Carrier; poses Stand, Sit, Lie, Work) and
  `Way_In` / `Way_Out`, read by every view through one API (`ServicePlaces`). The former socket names (`WorkSocket`,
  `PatientSocket`, `StaffSocket`, `TrolleySocket`, `BedSocket_*`, `EntrySocket`, `ExitSocket`, `Seat`…) are gone from the
  models, the example scenes and the code; a bed's, stretcher's or wheelchair's rider point is `RiderSocket`. Your own
  models and scene nodes with the former names need the new ones (an item carrier's `parkAt`, `transferAt`, `remountAt`
  and a reaction's `place` name them too). The drawing is unchanged.

- **Continuous example scene and Library section.** The example *Dairy line* (`Dairy_Line.unity`, now in the Continuous pack,
  with its card): tankers poured into a silo through a Flow Discharge, a pasteuriser, a buffer tank whose level band is
  kept by two reactions, and a rotary filler; it gives the same results in the scene and headless. The Library shows the
  *Continuous* module as a section of its own, the dairy presets under *Examples* (no longer folded under the Tank,
  Flow Station and Flow Filler tiles); the pipe tees are now *Splitting Tee* and *Joining Tee*. The pipes between flow
  elements are drawn in the editor as soon as they are connected (they appeared only when the scene repainted), a
  tank's level shown before a run is no longer saved into the model's rest size, and the pipe runs no longer count in
  an element's footprint (`simulean_model section=layout`, framing).
- **People figures in the view check.** `simulean_capture at=… until=` (and `check=true` at one moment) now answers,
  when the run draws people, how many stand in an obstacle (the walk grid, else the building's walls), pile up at rest,
  stand off their element's seats or sockets or beyond them, are drawn in the wrong pose (a patient on a couch standing,
  someone seated without a seat), jump between frames, and how many items are stacked without a carrier or drawn at a
  stand-in workstation — per element or team and overall, so a people view is judged by numbers.
- **Continuous processes in the scene.** The *Continuous* module's elements — Flow Source, Flow Sink, Tank, Flow
  Station, Flow Split, Flow Merge, Flow Discharge, Flow Batcher, Flow Filler — are now scene components (Library ▸
  Continuous), with presets that carry their 3D models: Process Tank, Process Silo, Pasteuriser, Rotary Filler and pipe
  tees. Connecting two flow elements makes a material connection, drawn as a pipe whose markers move with its rate; the
  Connect tool and `simulean_connect` refuse ends that do not fit and say why. A tank's level shows on its model, a
  filler's carousel turns with its fill rate, and the element inspector shows rates, levels and quantities. A scene runs
  exactly as the same model headless. User guide: `Assets/Docs/Continuous_Processes.md`.
- **A Combiner can copy its components' labels to the main item** (`copyComponentLabels`, off by default): each label
  the main item lacks is copied from the components, the first one carrying it wins — a patient matched with a bay
  token takes its `bay`. Every existing model unchanged.
- **Patients lie down.** A person riding a bed or stretcher is drawn lying on it, head to the head end; a person on a
  couch or table lies along it (`patientHead = PlusZ` for the operating and imaging tables), and the theatre's drape
  shows while a patient is on the table. View only: results unchanged.
- **People cost half as much to create.** A person's look (Operator Appearance) builds only the model it shows, male or
  female, and the other the first time it is shown, so a patient or member appearing mid-run instantiates one person,
  not two: fewer long frames when many patients arrive at once. View only: results unchanged.
- **Patients are drawn in their own bay.** An element with `slotLabel` and `workNodes` (Multi-Server, Queue, Delay) now
  draws each item whose label names a work node in that bay: its bed or stretcher on the bay model's trolley place,
  head to the head-wall, or the patient on the couch; items without the label keep the element's own layout. A bay's
  own trolley is hidden in the bay its patient is drawn in. View only: results unchanged.
- **Beds and stretchers are pushed, and parked in the rooms.** A person carrying an item on a carrier with a driver
  socket (a bed, a stretcher) pushes it from that socket, foot end first; an element's `carrierLead = Head` brings the
  carriers moved into it head first, the person at the foot end. A crew held with its patient (`processBy.release =
  AtElement`) is drawn pushing the patient's carrier, and walks it back empty when the patient is put on another. The
  Item Carrier's new **Park** action leaves the carrier at the room's `TrolleySocket` / `BedSocket_In` while the item is
  there, can roll it to an exit park and brings it back when the item is done (a transfer place, then a remount socket);
  `showOwnCarrier` shows a bay's own trolley only while its slot is empty. `simulean_validate` reports misused carrier
  settings as errors. View only: results unchanged.
- **Emergency department showcase.** A new example scene, *Emergency department*
  (`Showcases/Emergency_Department`): about 100 attendances a day, walk-ins and a closed fleet of six ambulances,
  triage, resus, a 14-bay majors area, CT and X-ray trips, fast track and boarding against an offer of ward beds, with
  the Experiment workspace's named scenarios and staffing levers. It runs the reference model `emergency_department`
  as a scene and matches its KPIs. The departments are laid out to scale with the library's healthcare models
  (treatment bays, consultation rooms, CT and X-ray rooms, ambulances, stretchers, waiting seats, staff by role).
  Each majors and resus bay is a token the patient carries (label `bay`, B1–B14, R1–R2) from its allocation to the
  exit, so a scene can draw the patient in its own bay; the waiting queues let a patient go for each bay that comes
  free. The KPIs stay within run-to-run noise.
- **Surgical block showcase.** A new example scene, *Surgical block* (`Showcases/Surgical_Block`): 12
  scheduled theatres in three specialty clusters and an emergency theatre, elective lists from a booking table,
  pre-op holding, anaesthetic rooms, turnover by cleaning crews, sterile sets from a central store, PACU and ICU. The
  Experiment workspace compares list orders, fewer sterile sets and the emergency-theatre policy. It runs the
  reference model `surgical_block` as a scene and matches its KPIs, drawn with the library's theatre, anaesthetic-room,
  pre-op and PACU bay, bed and scrubs models. Patients are the library's animated patient, so they lie on their beds in
  the pre-op, paediatric, PACU and ICU bays; in *Emergency department* the ambulance patients lie on their stretchers and the majors patients on a bed in their bay.
- **Staff walk in the healthcare showcases.** In *Emergency department* and *Surgical block* the doctors, nurses,
  porters, paramedics and theatre teams walk between their homes (staff bases, rooms, anterooms) and the stations, at
  1.2 m/s (1.0 m/s pushing a bed or stretcher), and the porters' carries take the walk instead of a fixed time. The
  reference models walk the same way; their KPIs move by minutes (door to doctor +1 min, turnover +1 min, the wait on
  the table for the PACU now counts the porter's walk to the theatre exit).
- **A Combiner's labels on entry and item statistics reach the run.** A scene dropped a Combiner's *Labels on Entry*
  and *Item Statistics* (and hid them in its inspector), because a Combiner has no admission rule; they now apply as on
  any station. No existing scene set them, so results are unchanged.
- **Transfer element: a conveyor junction as one module.** A pop-up transfer, corner or angled merge with several
  inputs and outputs holds one item at a time. Its time depends on the pair it serves: the input leg and the output
  leg at its speed, plus a lift (`liftTime`) when the heading changes by `liftAngle` (default 60°) or more. With the
  defaults it takes 0.8 s straight through and 1.5 s sideways. The output is chosen when the item enters and kept: the
  item waits in the module until that output has room. Back to back, items follow each other at the module's own
  time when the next lane has room: an item runs its out-leg while the one before clears the lane's entry. Input
  priority and an admission on `origin.name` work as elsewhere.
- **Photo-eyes on lanes.** A Length-Limited Queue takes `sensors` (name, distance from the entry, lane, jam time).
  Each one is blocked while an item covers it, at the lane's own positions, so a stop of the lane shifts its
  crossings. The sensors raise the signals `EyeBlocked`, `EyeCleared` and `EyeJammed`. A reaction can keep only one
  sensor's signals (`sensor`) and read `signal.sensor`, and `eye('Lane', 'PE1')` reads a sensor (1 blocked, 0 clear).
  A lane without sensors runs exactly as before.
- **A picking station routes its returns.** `returnsStrategy` chooses among the returns port's destinations, as an
  `outputStrategy` does, so source containers go back by their content with no router after the station. Behaviour
  change: all of a station's `ReturnsOutput` connections are now used (by default the first that can take the
  container). Before, the last one replaced the others.
- **Conveyors with a shape, the Transfer and photo-eyes in a scene.** A roller conveyor takes `segments` (straights,
  arcs, inclines) and a `surface` (rollers, belt, gravity rollers, slide); its lane then takes its length and drawn path
  from that centre line. The Transfer element has its scene component: a module with ports whose legs and headings
  come from the module, a body generated from the ports (or the kit's pop-up where they match it) and items drawn
  edge to centre to edge, lifted on a side move. A lane's photo-eyes are child markers whose LED shows the eye's
  state; a reaction filters by photo-eye; a picking station takes several returns destinations and `returnsStrategy`.
- **Connecting conveyors adds Transfers where they are needed.** `simulean_connect` (and the editor's connect gesture)
  joins two conveyors drawn by their own rollers: in line it closes the joint; at a heading change it adds a corner
  Transfer where the centre lines meet (`piece=curve`: an arc on the next lane instead); a lane ending or starting on
  another's side splits that lane around a side Transfer (a merge or a divert), its photo-eyes and the reactions to them
  following the part they stand on and anything else that names the lane listed; a lane onto a Transfer gets a port. A
  joint that cannot be laid is refused with the reason and nothing changes. `piece=merge` is gone: an angled inlet is a
  side Transfer. The conveyor check reports a lane off its Transfer port, a heading change or a side joint without a
  Transfer, with the connect that fixes it. The Tote Spur Module preset is built on two Transfers.
- **A tote turns smoothly on a pop-up side move.** A Transfer's new view option *Item Turn* (`itemTurn`, default
  *Rotate*) turns an item that lifts for a side move to the output's heading over the lift and the out-leg, so it reaches
  the next lane already aligned with it and the lane takes it without a turn. *Keep Heading* keeps the old look (the
  item crosses sideways and the lane turns it). Straight-through items never turn. View only: results unchanged.
- **Lanes behind a reservation fill by length.** A station that reserves its exit, or a Transfer, now counts a lane's
  room by the item's length. A 2.3 m lane takes three 0.6 m totes behind it, as behind a queue; before, it took two.
- **Lanes can admit an item while the one ahead leaves.** A new conveyor lane option, *Admit While Leaving*
  (`admitWhileLeaving`, off by default), lets a moving lane count the place of the item at its front, the next to
  leave, as free for an item still on its way. A short zone between two Transfers that holds one tote then lets the
  module before it set its tote off while the tote on the zone runs off, as a moving belt frees its room, instead of
  waiting until it has gone. The lane never holds more than its room, and stops and photo-eyes work as before. It is
  offered as a factor in studies. Models without it are unchanged.
- **The fulfilment centre showcase runs on Transfers.** Its pop-up modules, corners and carton junctions are Transfers
  laid by the conveyor joiner, its station swaps one-tote lanes and its stations route their own returns; the hidden
  gate elements and the merge label are gone. A single-line bench's operator no longer walks the carton to the
  conveyor (its 27 s already include the carry). Results stay within the reference model's (orders 559.8 / h,
  goods-to-person utilisation 0.382, 5 seeds).
- **A conveyor route is one shaped lane; the conveyor kit's lane paths are gone.** `simulean_add_element
  type=Conveyor route=` lays one lane whose own bed has a straight per leg and an arc at each turn, at any angle up to
  170° (before: kit corner pieces, right angles only). Breaking: a lane's *Path Points* (`pathPoints`), the *Conveyor
  Path Piece* component, the kit's two-Delay junctions and the Curve90, Merge45 and Incline12 models are removed; a
  lane follows a turn or an incline through its bed's `segments`, and junctions are Transfers. Scenes that used them:
  give the lane a shaped bed (or lay it again with `route=`) and replace kit junctions with Transfers through
  `simulean_connect`. The fulfilment centre's incline is now a shaped belt lane, with unchanged results.
- **A picking station's returns destinations are one list.** The scene component's *Returns Destination* and *More
  Returns Destinations* are now *Returns Destinations*, in order (`returnsDestinations`); the example scenes are
  migrated.
- **Destination routing.** A new routing, `TowardDestination`, sends each item to the output on the shortest route to
  the element its label names (`outputStrategy.destinationLabel`, default `dest`), over the model's connections: a
  conveyor lane counts its length, a Transfer the legs of the pair an item takes through it, other elements nothing. `loadWeight` adds metres per item already on an output, so
  traffic spreads over parallel routes; routes of equal length go by fewer hand-overs, then to the first output in
  order. With `requireRoom` an item takes only an output with room now, or `fallbackOutput` (a recirculation) when none
  on its route has; without it, the item waits for its best output. An exit reserved before a job, a carrier, a walk or
  a milk run never sends an item off its route. A combiner is reached through its component inputs, and milk-run flows
  count as connections. An item whose destination no output reaches takes the fallback output, or waits and the model
  is warned; the build also warns about destinations known in advance that no routing can reach. Studies offer
  `loadWeight`, `requireRoom` and `fallbackOutput` only on elements with this routing, the fallback output limited to
  the element's outputs. No random numbers are drawn, so seeded results of other models are unchanged. Available in
  model files, the runner and code; not yet in the inspector.
- **Reference model `tote_transfer_loop`:** a tote loop of conveyor lanes joined by Transfers in the regression net —
  a merge with priority, a divert by destination with recirculation, a station spur with a photo-eye and a divert
  that fails.
- **Reference model `fulfilment_centre` on Transfers.** Its tote loop, corners and carton junctions are Transfers, its
  station swaps are one-tote lanes and its put walls and benches route their own returns. Recirculation is counted by a
  tally split by destination. Seeded results of this model change; throughput, station and AS/RS figures stay within
  noise. About 5 % more totes are on the loop, since a tote counts from the moment it enters a merge and the side legs
  wait longer for a gap. The one-tote zones between loop modules admit a tote while the one ahead leaves.
- **Totes cross conveyor transfers without a jump.** A conveyor lane takes a tote over where the element before it
  left it, and a transfer picks it up where the lane left it, so a kit whose pieces do not quite meet closes the gap
  over the lane instead of snapping. A tote keeps its heading until it stands at the module centre and turns there. A
  tote waiting at a lane's end stays out of a transfer that is busy with another one. View only: results unchanged.
- **Stacks rest on their carrier as drawn.** A Stacker lays items by their drawn height (a look scaled to 0.6× stacks
  at 0.6× its height), from the deck of a carrier's `LoadSocket`, so cartons fill a roll cage layer on layer from its
  floor, in the stacker and after the cage is released. View only.
- **Conveyor pieces must meet end to end.** `simulean_model section=conveyors` (and `simulean_validate`) now reports
  every piece that does not meet its neighbour end to end. That covers a lane's curve and its straight, a corner facing
  the wrong way after a lane moved, a loose kit piece or straight near another conveyor's end, and an end that lands
  on another conveyor's side. They meet when their end faces are within 1 cm and their headings within 2°; pieces side
  by side are reported as an S-join. The check also reports a lane drawn only by loose pieces, whose joints cannot be
  checked. Re-running `simulean_connect` now re-lays a corner that no longer fits the next lane's straight, and takes out a corner left on a lane that now runs in line. A
  corner that would not meet end to end refuses the whole connect, with nothing changed.
- **Conveyor merge modules.** `simulean_connect` lays a lane onto the side inlet, main inlet or outlet of a Delay drawn as
  the kit's 45° merge (a curve or straight as needed, a narrower lane allowed), and the conveyor check reports a merge
  module's inlets and outlet as joints.
- **Process equipment models.** Five new 3D models for liquid-food and process lines, built for the continuous-flow
  module: a stainless process tank, an outdoor storage silo, an HTST pasteuriser skid, a rotary filler, and a kit of
  hygienic pipe pieces (straight, bend, tee, valve, support). Each unit has inlet and outlet connection points. The
  tank and the silo carry a level indicator, the filler a turning carousel, and the pasteuriser and the filler a stack
  light. The components that use them follow with the module's Unity side.
- **Continuous flow: items in and out of the flow (engine).** Three hybrid elements join item lines and flow lines: a
  *Discharge* pours each item's quantity into the flow (at a rate, or at once into a tank) and sends the empty item on,
  a *Flow Batcher* cuts the flow into items of a batch size, and a *Flow Filler* fills each container that comes in up
  to its capacity. Tanks can carry level thresholds with a band, and raise *Level Reached*, *Full* and *Empty*; flow
  elements raise *Rate Changed*. Reactions can answer with three new actions: *Set Rate*, *Set Fractions* (a split's
  shares) and *Bypass* (a processing unit passed through). A new reference model pours batches into a buffer feeding a
  continuous line. Every existing model unchanged.
- **Continuous flow (engine).** A new optional module, *Continuous*, models material that flows rather than moving as
  items: sources, sinks, tanks, processing units with a yield and a hold-up, splits and merges, connected by flow. A
  rate solver keeps every flow at the rate the network allows and finds the exact moments a tank fills or empties.
  Stops either halt the flow at once or let the unit drain first, and each flow element reports quantities, rates,
  levels and time full or empty with the other statistics. Two reference models cover it. The Unity components and 3D
  models follow in a later step.

- **Optional engine modules.** An assembly that references the engine can now add element types without any change to
  the core: a public `EngineModule` class declares its handlers, settings classes, statistics and reference models,
  and an `ExtractorModule` declares the Unity extractors. The engine finds both among the loaded assemblies. Model
  files, the parameter catalog, the statistics vocabulary and the conformance checks then treat the module's types like
  built-in ones. A type declared twice is refused, naming the module. Models without modules are unchanged. This is the
  groundwork for the continuous-flow module and for downloadable packs.
- **Library models found by name, wherever they live.** Presets, icons, commands and the import rules find every 3D
  model through one resolver, by its folder or `Folder/File` name, never by path. A model that is not in the project
  is skipped with one warning instead of an error, and the warning names the content pack that provides it. The
  library's folders, member and item prefabs and example scenes are now classified into packs (Automotive,
  Shipbuilding, Ports, Healthcare, plus a Showcases pack for the large example scenes; Manufacturing and Warehousing
  stay in the core), and a test keeps the core free of references to them. This prepares the sector content to ship as
  separate downloads; nothing moves yet, and scenes are unchanged.
- **Operating theatre 3D model (Healthcare pack):** a generic 7.4 × 7.4 m operating theatre with its walls cut away
  at 1.6 m: operating table, two light domes on service beams, an anaesthesia machine and pendant, an equipment
  pendant, an instrument trolley, a scrub trough, a laminar-flow canopy and a drape. Named sockets mark the surgical
  team, the patient and the instrument set. Three bed sockets (in, transfer beside the table, out) give the bed's path
  through the room, and the doors, the canopy and the drape are nodes a view can drive. Three levels of detail stay
  within budget.
- **More people looks (Healthcare pack):** `Paramedic` (generic hi-vis vest with reflective bands, no text), theatre
  scrubs with a skull cap in three colours (`ScrubsGreen`, `ScrubsBlue`, `ScrubsMaroon`) and a `Cleaner` uniform, each in
  a male and a female look, listed in `PeopleLooks`. They share the existing bodies' texture space; the people atlas is
  re-baked (still 2048 px), so every HospitalPeople look has new UVs.
- **Ambulance 3D model (Healthcare pack):** a generic box-body ambulance, 6.50 m long, with no livery text. Its rear
  doors open 270° against the sides, and a column tail-lift lowers a level 2.15 m deck from the 0.70 m sill to the
  floor with the stretcher on it. The doors, the two deck leaves and the lift are named nodes a view can drive, and
  `UnloadSocket` marks the stretcher's place on the deck. Three levels of detail stay within the vehicle budget.
- **CT scanner and X-ray room 3D models (Healthcare pack):** a generic CT scanner, with a 2.0 m gantry and a 2.5 m
  table whose cradle slides 1.2 m into the bore, and the equipment of a general X-ray room: a floating 2.2 × 0.8 m table,
  a ceiling tube stand on rails hung from service beams, and a wall bucky. Both tables are 0.85 m high. Sockets mark
  where a trolley parks beside the table for a sideways transfer, and where the radiographer and the porter stand. Each
  model has a status indicator the state view can light. The cradle, the tube stand and the service beams are named
  nodes.
- **Treatment bay 3D models (Healthcare pack):** an emergency majors / resus bay (3.6 m), a pre-op holding bay (2.5 m),
  a recovery bay (2.8 m) and an anteroom trolley wall, with no marks. Each has a bed-head service panel, an IV pole
  and the bay's own parked trolley or bed, which a view shows while the slot is empty. Low capped screens and a
  curtain on slim posts keep the patient visible from the corridor. The closed and open curtain, the crash cart (resus),
  a boarding sign and a status indicator are named nodes. Sockets mark the carrier, staff, visitor and entry places.
- **Healthcare reference models `emergency_department` and `surgical_block`:** an emergency department (triage,
  resus, majors bays, imaging, fast track, boarding to ward beds, rostered doctors and nurses) and a surgical block
  (elective lists, 13 theatres with turnovers and induction during the turnover, sterile sets, recovery, ICU, add-ons
  and cancellations) join the regression net with their KPIs, levers and scenarios. Both use synthetic data only;
  their scenes will follow. The full-length runs are `emergency_department_16d` and `surgical_block_5w`
  (`referencemodels -- --on-demand`).
- **Smaller model library:** the PNG maps of the 3D models take 285 MB instead of 403 MB. Unity samples exactly the
  same values, because only unused channels and the encoding changed: occlusion is stored grey, metallic-smoothness
  stores nothing in G and B, and every map is re-encoded losslessly. `Tools/Blender/texture_diet.py` does this to
  existing maps, with a dry run first. New bakes are written that way by the Blender kit.
- **An item's place chosen by its label.** A Multi-Server, Queue or Delay with work nodes can give each item its own
  place there (`slotLabel`, e.g. `bay`): an item whose label names one of the work nodes is set down, treated and
  collected at that node — a patient keeps its bay through the stations of a treatment area. Its operators work there
  and its carrier starts from there. Models without it are unchanged.
- **A setup after the item leaves (a turnover).** A Multi-Server or Combiner with *Each Item* setups can run its setup
  after the item leaves (`setup.after`): cleaning a room, resetting a fixture. The server shows SETUP and takes no item
  until the turnover ends, also after the last item of a day; the time may read the item that left. With *Ready Ahead*
  (`setup.readyAhead`) an upstream station with *Reserve Exit* may reserve the place during the last minutes of the
  turnover, so its own job (a preparation) overlaps it. Models without it are unchanged.
- **Shifts per group of a team (rosters).** A downtime can stop only the members of a team whose properties match a
  condition: in a scene, the Downtime's *Team Members* (`shift == 'day'`) beside its *Team Targets*; in a config, the
  target `Nurses[shift == 'day']`. Day and night groups of one team keep their own shifts while the team stays one pool
  for its requests. A condition that matches no member, reads a field no member has, or overlaps another target of the
  downtime is a build error that `simulean_validate` names. A group's on-shift utilisation is a model KPI over its
  members' `utilization` and `state:OFF_SHIFT` (see the resources guide). Models without it are unchanged.
- **Turnaround of a team member after each task.** A team's *Use Turnaround* (`turnaround.*`): a member released by a
  task (a bay, a bed, a vehicle) is busy for its turnaround time before it is free again, optionally with a crew from
  another team that comes to it. The member shows SETUP meanwhile (WAITING_FOR_RESOURCE while its crew comes), the crew
  PROCESSING. It replaces an element of the flow standing for the cleaning, which kept the item waiting. A crew without
  a time or of the team itself is a build error that `simulean_validate` names. Teams without it are unchanged.
- **Fixes: a carried Separator, members held for an item that is gone, requirement queries that match nobody.** A
  Separator whose items are carried by a team (`transportBy`) no longer stops the run with "did not hand item … over to
  its transporter" when an idle member loads at once: each piece, and the container leaving by the output, goes on its
  carrier, with or without an `empties` port. A member held by `processBy` with release *AtElement* comes back when its
  item leaves the model without reaching that element (a sink, a cancellation, a patient who left without being seen);
  it used to stay HELD for good. `simulean_validate` warns when a way out of such a station does not pass the release
  element. A requirement query with `||`, `&&` or a field no member has is now a build error that names the station and
  the query (`simulean_validate` lists it) instead of a request that waits for ever; to accept either of two kinds,
  give those members a property and ask for it. In a list of items, a condition with `||` is now an expression over the
  entry (it compared the field with the whole text). Seeded results of models without these cases are unchanged.
- **Experiment records in the model.** A model can carry levers (`path: label=… min=… max=… step=…` or `options=a|b`,
  `load=true` for a table), named scenarios (title, one-line description, `path=value` values, one marked base) and a
  replication count; they are checked against the model (`ExperimentCheck`) and compared with confidence intervals and
  paired differences against the base (`ScenarioComparison`). A study can swap a data table for another one of the
  model with the factor `data:<table>.from`.
- **The runtime interface's Experiment workspace.** A model with levers or scenarios gets a live *Experiment* tab: pick a
  scenario, change its parameters (numbers with a field and a slider, choices, data sets), see what differs from the
  scenario, and apply it — before the first run, or *Apply and restart*; nothing changes mid-run. The HUD's headless run
  and Data read the model with the selection. Models without records keep the tab greyed.
- **Load your own data in the runtime interface.** A table the model's author exposes (a parameter
  `data:<table> load=true`) can be replaced from a CSV or Excel file in the Data workspace (*Browse…* on Windows, or a
  typed path): the file is previewed and checked against the columns the model reads and a build, then used from the
  next reset and in every comparison; *Back to bundled* undoes it. Scenario data sets are marked as such.
- **Excel tables read the same on every machine.** Numbers and dates in an Excel sheet are read in the invariant
  culture (2.5, ISO dates), not the machine's (2,5).
- **Compare scenarios from the runtime interface.** The Experiment workspace runs the ticked scenarios (and the current
  settings) with N replications in the background, the same seeds in every scenario, while the live run waits; the new
  *Results* tab shows each KPI's mean ± half-width per scenario and the paired difference with the base (better / worse /
  no clear difference), with Excel / CSV export. A comparison can be cancelled: the finished runs are kept.
- **`simulean_hud levers= scenarios= replications=`** sets a scene's experiment records on its clock (*Experiment* in the
  clock's inspector): lever records, the named scenarios as the study's scenario JSON plus `title`, `description` and
  `base`, and a comparison's starting replications (`append=true` adds, `-` clears). The answer checks each record against
  the model and counts the comparison's runs; `simulean_validate` reports the records' problems and builds the model with
  each scenario.
- **A scene runs as a Windows player.** `SimuLean.Unity.Editor.PlayerBuild.Windows` builds one scene from the command
  line (`-executeMethod … -scene <scene> -out <folder/Name.exe>`). In the player the results and the settings live in
  `Documents/SimuLean/<product name>/`, data tables run on the rows stored in the scene (an SQL or file table must be
  loaded before building; one that was not stops the run naming it), and the HUD's headless run says it ran in the
  player. `-simulean-smoke [seconds]` checks a build unattended: live run, the HUD's headless run, its export, exit code.
- **Fulfilment centre showcase** (scene `Assets/Scenes/Showcases/Fulfilment_Centre.unity`, reference model
  `fulfilment_centre`, the Warehousing pack's fulfilment presets): a tote-based e-commerce fulfilment centre — receiving
  with decanting at four doors, a four-aisle shuttle AS/RS of 12 levels with level buffers and lifts, a tote loop on the
  conveyor kit, six goods-to-person stations, two put walls with their packing benches, four single-line benches, a
  cross-belt sorter of 82 carriers into 22 roll-cage chutes, cage staging and four dispatch trailers released at the
  cut-offs; 25 people at work, the pallet-truck drivers and cage pushers among them. Synthetic data. About 560 orders
  an hour, goods-to-person stations 38 % busy, about 570 storage moves per aisle-hour, sorter recirculation 1.6 %.
- **Fulfilment-centre 3D models** in the library (`Art/Models/`), baked with three LODs and one material each: a shuttle
  AS/RS kit for totes (`ToteShuttleAsrs`: rack bay and end, lift zone, tote shuttle with telescopic arms, tote lift with
  its carriage, level buffer, aisle rails, top walkway, zone fence), a cross-belt sorter kit (`CrossBeltSorter`:
  straight, filler, curve, induction, chute into a roll cage), a goods-to-person station (`G2PStation`) and a put wall
  of 70 cells with put and complete lights (`PutWall`), a conveyor kit (`ConveyorKit`: 90° curve, 45° merge, pop-up
  transfer, 12° incline), a decant station, multi-line and single-line packing benches, a carton erector, a pallet lift
  table, a cage pusher (male and female) with its push walk, a dock leveller and a semi-trailer with its doors open; the
  totes have a content socket. Generic designs, no marks; their scripts and specs are in `Tools/Blender`.
- **Reference model `fulfilment_centre`:** an e-commerce fulfilment centre in the regression net — a four-aisle shuttle
  AS/RS (level-bound shuttles, level buffers, double-load lifts, calls delivered through its output), a tote loop of
  transfer modules, six goods-to-person stations with two put places each, two put walls and four single-line benches
  picking from batch totes, a cross-belt sorter of 82 carriers into 22 cage chutes, decanting fed by a base-stock
  replenisher per receiving door, pallet trucks and cage pushers under traffic, slot-lane staging and the cut-off cage
  release. Synthetic data generated with a fixed seed; the stationary design point and the late-wave day run on demand.
- **Warehousing: fulfilment-centre presets.** Nine presets place the pieces of a tote-based fulfilment centre from
  existing elements, wired inside and with realistic defaults: *Shuttle AS-RS Aisle*, *Tote Spur Module*, *G2P
  Station*, *Put Wall + Packing Benches*, *Single Bench*, *Decant Station*, *Cross-Belt Sorter* (built with the engine's
  sorter helper, its carriers drawn moving), *Dispatch Dock* and *Fulfilment Waves*. No element or result changes.
- **Multi-level storage with one shuttle per level.** A storage's lane grid stacks `countY` levels `pitchY` apart (`{y}`
  in its pattern) numbered from its `level`, and gives its lanes named values (`properties = "aisle=1"`); a listed lane
  has `level` and `properties` too. Lane scores read `lane.level` and the lane's properties. A team requirement can
  compare a member with the move it serves: `transportBy.requirements[0].query = "level == lane.level"` with members
  whose property `level` is their level binds each shuttle to the lanes of its level (`lane.x` is a new request root for a
  storage's moves, also in request orders). `placementFilter` (e.g. `lane.level == item.level`) keeps put-aways and
  blockers moved aside on their level, and `laneLabels` writes lane fields (`level`, a property) on each load as it is
  placed. All off by default: existing models and their seeded results are unchanged.
- **Two-stage storage moves (shuttle → level buffer → lift).** `inboundPerIoNode` on a storage counts the inbound
  capacity at each I/O node, so one level's in-buffer does not wait for another level's shuttle. `reserveExit` now works
  on a storage too: a retrieval or pass-through release starts only with a place reserved where its routing sends it
  (a level's out-buffer, e.g. routing `item.level - 1`), and the shuttle carries the load to that element. A dynamic
  Milk Run's `oneStopPerTrip` makes a loaded train take more only from the same origin for the same destination: a
  double-load lift serving one level a trip. All off by default; seeded results unchanged.
- **A storage delivers called stock through its output.** `publishTo` (a model list) publishes a storage's loads while
  it keeps its output connection: a load a station calls (`callFrom` / `callTo`) or a lane pulls (`pullsInTransit`) leaves
  the storage the modelled way — out-buffer, lift, spur, conveyors — with its caller's name written on it (`callerLabel`,
  default `dest`) for the routing on the way, instead of being handed over at the caller. The caller's place stays
  promised until the load arrives. Off by default; seeded results unchanged. With it: a milk run forgets an origin's
  per-item routing choice once a train takes the load (a load coming back to that origin is routed anew), and a link
  or carrier counts a place already promised to the very load it moves as room for it.
- **Rail lanes: level shuttles on one aisle rail.** A team rail's *Lane Key* (`rail.laneKey`, empty by default) names a
  member property, e.g. `level`: members with different values run on separate tracks of the same rail and pass each
  other freely, while members with the same value keep their order and the gap as before. One team of level shuttles per
  aisle now shares the aisle's rail, each shuttle drawn at its own level and place. Every member needs the property.
  Unset, nothing changes: seeded results are the same.
- **Storage initial contents: a label-records column.** A contents table may give a load's labels as records in one
  column (`labels`, renamed by `contentsLabelsColumn`): `stock_S0042=12; class=A`. A stock of hundreds of SKUs, one per
  tote, takes one column instead of one per SKU, so the table stays small. Tables without the column read as before; a
  plain label column named `labels` is now read as records (rename it, or name another records column).
- **Conveyors with carriers** (`entryPitch`, `entryPhase` on a Length-Limited Lane with a speed): an item enters only as
  a free carrier passes the entry — a sorter's trays, a chain conveyor's carriers — one item per carrier, and waits
  upstream in between; lanes of one carrier chain hand items on at the carrier they ride. Off by default: every
  existing model is unchanged.
- **Merge priority** (`inputStrategy.priority`, `priorityLimit` on any element; inspector *Inputs served first*): a freed
  place goes first to the named inputs — a main line before a side spur — with an optional limit of items in a row
  after which an input that waits takes its turn. Onto a lane with carriers, the side input takes only the carriers the
  line leaves free. Off by default: every existing model is unchanged.
- **Cross-belt sorter** (Warehousing; engine `CrossBeltSorter.AddTo`): a sorter loop built from existing elements —
  lanes with carriers between the induction and the chutes, the ring served before the induction, chutes that admit
  their route, items that go round while their chute is full and a reject chute after 3 rounds (or with no
  destination). The **Carrier Chain View** moves a sorter piece's carriers with the ring's speed and phase.
- **Slot lanes** on the Length-Limited Queue: `slotLane` (*Slot Lane*, no speed only) makes each lane a row of fixed
  slots (default item length + gap apart) where pallets or roll cages stay where they are set until they leave.
  `slotAccess = Tail` (the default): a load goes right behind the rearmost one, as a truck driving in from the tail, and
  the lane's head leaves first; `Side`: every slot is reached from a walkway, a load takes the free slot nearest the head
  and the oldest leaves first. `slotNodes` (*Slot Nodes*, a transport node per slot): a carrier sets each load down and
  collects it at its own slot, one carrier per lane at a time. Off by default: results unchanged.
- **Picking Station: orders on named cells, batch totes as sources, a goods-to-person view; Delay reserving its exit.**
  `cellLabel` puts each open order on the cell its label names (`side` = 0 / 1 for PUT A / PUT B); an order whose cell
  is taken waits although another is free. `subItemStock` counts a source container's pieces (its sub-items by type)
  as its stock besides its `stock_<SKU>` labels, and a line moves those pieces into the order: a put wall or a bench
  serves from the batch totes a goods-to-person station filled. A `Delay` takes `reserveExit`: an item's delay starts
  only once its place downstream is reserved — a swap onto a station place starts when the place is free; the source
  an order on its way needs stays at the station meanwhile. A station model with a `SourceSocket` draws the source
  being picked from there and the next on `PreSource`, the open orders on their cells; on a model without a
  `WorkSocket` an order being closed stays on its cell instead of the station's top. All off by default: models and
  seeded results unchanged.
- **Picking Station: complete orders keep their cell while they wait downstream; cell lights.** With several open
  orders, *Hold Cell Until* (`holdCellUntil`) names the element downstream — the queue complete orders wait in for a
  packer — until whose exit a complete order keeps its put-wall cell: it counts among the open orders and stays drawn on
  its cell, so no new order takes a cell that still shows a complete one, and the packer collecting it lifts it from
  there. The view option *Cell Lights* switches the model's `PutLight_k` (the cell a line is being picked into) and
  `CompleteLight_k` (a complete order waiting); the node names are settings. Both off by default: models and seeded
  results unchanged.
- **Picking Station: order lines take the picker.** *Line Resources* (`lineResources`, off by default; source
  containers) makes each order line — its turn and pick — ask the station's Process resources (`processBy`), hold them
  for the line and release them after it, besides the order's own process. A picker standing at the station starts at
  once, so throughput does not change and the picker's utilisation is the station's processing share (a goods-to-person
  picker or a put-wall putter no longer reads 0). Unset, results do not change.
- **Decanting into stock:** a Combiner takes `stockFromComponents` (*Components as stock*): when an assembly's process
  ends, each component's units (label `units`, else 1) are added to the main item's `stock_<SKU>` (SKU = label `sku`,
  else the component's type; `stockSkuLabel`, `stockUnitsLabel` and `stockLabelPrefix` rename them). A case decanted
  into a tote fills the tote's stock, which a Picking Station with source containers picks from. Off by default:
  results unchanged.
- **Base-Stock Replenisher: a reorder point per SKU, consumption from picks, an initial pipeline and loads drawn with
  their pieces.** Each SKU can order at a reorder point (*Use Reorder Point*, `skus[i].reorderPoint`, in stock units):
  whenever stock on hand + on order falls to it, loads are requested one at a time. A load holds `piecesPerLoad` ×
  `unitsPerPiece` units (`unitsPerPiece` also labels each piece `units`). *Observe Picks* lists Picking Stations whose
  picks count as consumption, a unit per piece (SKUs not in the table are ignored, so one replenisher per supplier can
  watch every station). `initialOnOrder` loads are on order at the start, ordered at time 0 in trucks of
  `truckloadSize`. *Draw Pieces* draws each load with its pieces on it, so a line-side unpacker takes them off one by
  one. The SKU table file takes the new columns. Without them nothing changes: base stock, as before. The pick face
  and the replenisher share the piece layout, which now fits a piece exactly as wide as a load's share (four 0.3 m
  cartons across a 1.2 m pallet) instead of losing a column to rounding.
- **Expressions: `item.content`,** the items an item carries (a container's sub-items: a batch tote's pieces, a pallet's
  cases; 0 for none). A routing can tell an emptied container from one with parts left. A label named `content` still
  hides it. `content` joins the names a storage's `laneLabels` or a caller label cannot write.
- **Timed release of a Stacker's open stacks.** A reaction's *Release* action now also acts on a Stacker: it closes every
  open stack, or the one on a given position, even if partial, and sends it on (roll cages released at the carrier
  cut-offs). The new clock signal *At Times* fires a reaction at each time of a list (`atTimes`). Nothing changes in a
  model without such a reaction.
- **Tallies in the full study answer.** A `detail=full` answer (`simulean_run_headless`, `simulean_results`, the runner)
  gives each element's item statistics with its other statistics, under the names a metric takes
  (`tally:cycle:p95`, `tally:cycle[late]:count`; per tally the 20 split values with the most items, the others counted
  under `tallySplitsLeftOut`): a cycle time or a split by cut-off no longer has to be asked for as a named metric.
  Across replications a split's `count` is now 0 in a run without a value, as the metric reads it — the summaries of a
  study's export (`summary` table, *Elements* sheet) change where a split value was missing from some runs (before,
  averaged over the runs that saw it); single runs and the baselines are unchanged.
- **Conveyor corners, junctions and transfers laid by the commands, and a conveyor joint check.** `simulean_connect`
  between two conveyor lanes that meet at a right angle places the conveyor kit's 90° curve (carton lanes) or a pop-up
  transfer crossed sideways (tote lanes) on the next lane's entry and trims both lanes so their lengths are what is
  drawn (`piece=auto`, the default; `none` / `curve` / `transfer` / `merge`); a pop-up divert or merge, or a 45° merge,
  only when asked. Connecting again re-lays the corner. `simulean_add_element type=Conveyor route='x,z;…' laneWidth=…`
  lays a lane with a curve at each right angle. `simulean_model section=conveyors` lists the conveyors and every bad
  joint — missing corners, gaps, overlaps, side offsets, height steps, conveyors through each other, lanes longer than
  drawn — with its fix; `simulean_validate` warns about them. The *Tote Spur Module* preset now butts its transfer
  modules onto its lanes (they stood 0.4 m off): spur modules placed before report a gap or overlap until placed again.
  Transfers laid by hand are re-laid on the kit too: `simulean_connect` between a lane and a transfer's Delay (a
  divert, merge, swap or corner built as Delays drawn as conveyors) lays the kit's pop-up module for it — alone or with the Delay beside it — and snaps every lane meeting it
  to its sockets, moving a lane up to 0.1 m off the line onto it; the Delays' times stay. An in-line joint's side offset
  up to 0.1 m is now closed too. `laneWidth=0.56` / `0.76` sets the lanes' width in the same command. Every fix
  `simulean_model section=conveyors` proposes is a connect that lays something there (tried without changing anything),
  so applying them in turn clears a line.
- **Agent commands: list items taken out, items chosen by a field.** `simulean_set … remove=true` (and `simulean_apply`'s
  `{"op": "set", …, "remove": true}`) takes items out of any list-valued setting, chosen by the key's last index: a
  number (`edges[3]`), an id or pattern (`zones[Bridge*]`) or a field match (`edges[nodeA=In 1a.*|nodeB=In 1a.*]`, an
  object field by its name, `&` between terms). One undo step; the answer lists what was removed and how many are left; a
  match of nothing is refused. The same field match chooses items to set (`edges[nodeA=S*].capacity`). Removing a
  transport node now takes its tracks with it instead of leaving them with an end set to none.
- **Conveyor lanes turn their corners.** A Length-Limited Lane can draw its items along a path instead of a straight
  line: *Path Points* (`pathPoints`) lists the conveyor pieces it runs over in flow order — a kit curve stands for its
  path nodes, a roller straight for its ends, a group for its pieces, a single node or waypoint for its position — and an
  item d along the lane stands the same share along the path, facing along it, so cartons follow a curve or a transfer
  instead of cutting across it. A *Conveyor Path Piece* on a pop-up transfer picks its run (through, side, merge) and can
  keep a tote's heading as it crosses sideways. A path whose length differs from the lane's by more than 3 % is drawn
  proportionally and warned once. Off by default; view only, results unchanged.
- **Milk Run view: a lift's carriage draws the train.** *Vehicle View* `Model Part` (`vehicleView`, default `Tractor`)
  draws the trains with a node of the milk run's own model (*Vehicle Part*, default `Carriage`): it moves over each
  leg's time to the stop — only in height with *Vehicle Vertical Only* (on by default) — the depot without a node being
  its rest pose, and the carriers ride its `Place_1`, `Place_2`… (or `CargoSlot_…`) nodes. The *Shuttle AS-RS Aisle*
  preset's lifts use it. A train of an abstract team with no member view and no *Tractor Prefab* is no longer drawn as
  a grey box gliding between the stops (a movement the model does not have): it is not drawn, with one warning naming
  the keys to set. View only: results do not change.
- **Views: where held loads are drawn.** View options, off by default (results do not change): a Stacker's *Stack
  Layout* `Layers` fills each layer side by side (from the item's footprint and *Layer Size*, or *Layer Columns* ×
  *Layer Rows*) and its *Stack Carrier* (a roll cage, a pallet) stands under the released stack and travels with it; a
  lane grid's *Place Offsets* draws a double-deep lane's places side by side along its depth; a team's *Reach From
  Track* keeps a shuttle's body on its aisle while the tote and the model's arms reach across to the lane; a Picking
  Station's *Open Order View* hides the open order containers not being picked into, or draws only those on the
  model's sockets.
- **Storage view: instanced stored loads.** A Storage System's *Instance Stored Loads* (off by default) draws the
  loads resting in its lanes GPU-instanced — a few draws per mesh, material and colour instead of one renderer per load —
  with the same model, colour, place and LOD; a load is an ordinary object again while it moves (a shuttle, a crane), and
  a click still selects it. For storages of thousands of totes. View only: results do not change.
- **Containers show their fill from labels.** Set Item Look has a *Fill label* (`fillLabel`: a label, or a prefix ending
  in `*` whose numeric labels are added up, e.g. `stock_*`) and a *Fill capacity* (`fillCapacity`; absent = the item's
  `capacity` label): the item's view draws a fill level inside it that follows those labels, so a stock tote fills when
  decanted and empties as it is picked. Off by default; view only, results unchanged.
- **A Combiner can carry its components on a main item it does not draw.** `drawMainItem` (Attach mode, default on):
  off, a main item that only carries the components (a batch header with a tote on it) is hidden once it carries them,
  and they ride on its base, where it stands on the conveyor, instead of on its top. View only: labels, item sizes and
  results are unchanged, and a Separator gives the components back drawn (the header stays hidden).
- **A person who pushes his load pushes it on the floor.** A team member whose 3D model has a `PushSocket` (the cage
  pusher) no longer carries its roll cage lifted at his hands: the cage stands on the floor in front of him, its open
  side leading, and he walks with the push animation while it has one. Models without a `PushSocket` (forklifts, AGVs,
  porters, people carrying small items) are unchanged. View only: times and results are unchanged.
- **Conveyor items move smoothly over transfers.** A conveyor lane (a Length-Limited Lane with a speed) draws its items
  by their centre: an item travels from the entry to the exit at the lane's speed and leaves the moment it gets there,
  with no stop at a free lane end, no surge onto the next transfer and no jump onto the next lane; the head of a queue
  waits with its centre at the exit. A transfer drawn as a conveyor (a Delay of one item between conveyor lanes) moves
  its item at the lane's speed and spends the rest of its time standing at the module centre — a pop-up transfer's lift
  and turn —, so a through transfer at the lane's speed just flows. View only: times and results are unchanged.
- **Hand-overs, hidden pads and open doors drawn as they stand.** A cage pusher picking a cage up turns to face it and
  pulls it from where it stands to his push position, instead of the cage jumping to him. A queue whose pad is hidden
  (`showFootprint` off) draws its items on the floor, not on top of the hidden pad. A wall opening's `open` (0–1) keeps
  a door open when the scene is opened again. View only: times and results are unchanged.
- **A pallet truck driven forks first: its operator walks ahead facing the way it goes.** A vehicle walked by a person
  (its child with an Operator Appearance) gets a *Walker* setting on its animator: *Pulls* (the pallet truck operator)
  puts the person ahead of the leading end, *Pushes* behind the trailing one, turned to face the motion, whenever it
  drives its other end first on a two-way track; standing, he keeps the prefab's pose at the tiller. *None* (default)
  leaves every other vehicle as it was. View only: results do not change.
- **Element Label without text.** *Show text* (default on) off draws no text: the label only hides the element's items,
  for an element that is not on the floor.
- **Unit loads fit their pieces by nominal size.** A piece model a few millimetres over its nominal size no longer loses
  a row on a pallet, and pieces are turned a quarter when that fits more per layer: eight 400 × 300 cartons per
  1200 × 800 layer instead of four, so replenishment pallets are drawn at their real height.
- **Where a run's start-up goes.** Every run in Play logs one console line, `[SimuLean] Start-up of '<scene>' … ms:`,
  with the time of each phase — the scene's extraction, the model's data tables, elements, resources and wiring, the
  checks, binding, each element's start (by type: a storage's initial stock shows there), the views and the first
  frame's advance — so a slow start in a large scene can be traced to its phase. Measuring only: results do not change.
- **Storages with a large stock: a faster Play start and less work per event.** A storage makes the views of its initial
  loads from its *Initial Item Prefab* in one batch instead of one copy at a time, and a look variant (Set Item Look
  with a variant) given to thousands of loads at once no longer reads every listed material's name for each of them: the
  container terminal's start-up went from about 1.9 s to 1.4 s, the fulfilment centre's from 3.6 s to 2.5 s. The view
  lays out only the lanes whose loads changed (the storage names
  them, `StorageSystem.LaneContentsChanged`) instead of going through every lane at every event, so a storage of
  thousands of lanes starting with thousands of loads in stock enters Play much faster, and each put-away or retrieval
  in the run touches one or two lanes. An item visual without item views no longer allocates when it is bound. View
  only: what is drawn and every result are unchanged.
- **Faster model copies.** Copying a model (every study check, every run of a study) reads each settings type once and
  copies data-table columns whole: about 40 % faster on a model of several hundred elements with large tables.

- **Container terminal showcase, second review** (scene `Container_Terminal`, reference model `container_terminal`,
  baseline regenerated). Each yard rack has an in bay and an out bay side by side, each with its own arms, and an AGV
  enters a bay straight along its axis from an approach point a body and its gap before it; idle AGVs park in the gaps
  between the blocks; a pickup lane's two trucks each have their own place and box (two combiners); the trucks waiting
  for the in-gate are drawn as two lanes of four on the access road (a length-limited queue), the rest wait outside the
  terminal (counted on a label); delivery boxes take their shipping line's colour as they are loaded on the truck; the
  sea no longer shows inside the ship's open holds; the trucks are made facing the way they drive, so one that passes
  the gate's queue at once no longer crosses the road sideways. KPIs over the 24 h call (seed 1204): berth moves per
  hour 180.1 → 179.9, AGV utilisation 55.6 → 54.5 %, cranes waiting for an AGV 3.2 → 2.5 %, rehandles per 100 yard moves 7.8 → 7.9,
  truck turn 44.23 → 44.26 min, forced deadlock resolutions 84 → 59.
- **Container terminal showcase, after the author's review** (scene `Container_Terminal`, reference model
  `container_terminal`, baseline regenerated). The AGVs reach and leave each quay crane's hand-over place along a
  straight 16.5 m of lane (a hand-over lane for the odd bays and one for the even bays beside the pass lane, their lanes
  across the land rail 23 m each side of the bay, outside the legs of a crane working it), so they stand aligned under
  the crane and the portal trolley sets the box down and lifts it without turning; the yard's cranes carry a box from a
  rack or a truck straight to the stack its placement picks (`deliverToLane` on both halves of a block) and from a stack
  straight to a rack; the lifting AGVs set their box down on a rack's arms (new Quay kit model `AgvRack`) and back out
  from under it, or drive in under a box there and lift it with their deck; quay and stacking cranes start spread over
  their zones; a delivery lane's two trucks stand side by side. KPIs over the 24 h call (seed 1204): berth moves per hour
  151.5 → 180.1, ship turn 19.8 → 16.7 h, AGV utilisation 65 → 56 %, cranes waiting for an AGV 11.4 → 3.2 %, rehandles per
  100 yard moves 7.7 → 7.8, truck turn 44.3 → 44.2 min, forced deadlock resolutions 84 → 84 (a known limitation).
- **Fix: a stacking crane setting a box down on a rack lowers it onto the rack's arms** (a queue with an item position
  of its own, fed by a storage whose output its team carries): it lowered the box to the ground and the box jumped up
  onto the arms. Drawing only; results unchanged.
- **Fix: a quay crane starting a bay's first move from elsewhere sets the load down on its riding platform at that bay**
  (the platform's place where the crane works the lane, not where it stood as the step began): it carried the box back
  to the place it came from. The `quay_work_sequence` baseline changes (a shorter makespan).
- **Rail teams can start spread over their zones:** `rail.startInZone` (*Start In Zone*): at the run's
  start each member stands at a point drawn uniformly in its zone, the gap kept from its neighbours, from its own random
  stream. Off by default: nothing is drawn, results unchanged.
- **Vehicles that drive either end first:** a network team under traffic control takes `bidirectional`
  (*Bidirectional*): a turn takes the smaller angle to either end, so a vehicle backs out of a dead end (a rack bay, a
  parking spur) instead of turning round, and its view drives it backwards. Off by default: results unchanged.
- **A separator's places:** `slotNodes` (*Slot Nodes*, a node per place): an item keeps the place it arrived at and a
  carrier collects its contents there — two trucks side by side in a transfer lane, each box lifted off its own truck.
  Absent: the separator's location, as before.
- **Views:** a queue with an item position of its own (a rack's `Place` socket) tells a crane or a vehicle where a load
  set down at its point will rest; a vehicle never draws a load below where it rests while it sets it down or lifts it;
  a load handed onto a riding platform's socket keeps the end it leads with instead of turning round in the air.
- **Editor usability:**
  - SimuLean scripts show the SimuLean logo (or their element's own icon) in the Project window, the Inspector and the
    Hierarchy (where Unity shows a script's icon), and no longer as an icon over each element in the Scene view.
  - The Place tool's turn ring stays outside the object at any zoom and only its band turns, so a drag on the object
    always moves it; a drag on empty space pans the view (Shift: rectangle selection). New: Select All of a type,
    Align in Row, Distribute Evenly.
  - Leaving the Connect tool returns to the Place tool. Connecting is easier to aim (a margin round each object, the
    line snaps to the nearest valid target) and works with two clicks as well as by dragging; *Connect Selection in
    Order* chains the selected elements along the line's main axis (X or Z).
  - Several elements of one type can be edited together; a short notice says how many were changed.
  - Experimenter: compact inspector with counts and in-place validation, and an Experimenter window with a scenario
    grid (copy / paste with Excel) and results by scenario.

- **Fix: a crane waiting at a level crossing no longer stalls the traffic.** A crane whose move waits for a vehicle to
  clear one crossing closes none of its move's other crossings meanwhile, and a vehicle waiting at a crossing such a crane
  closes is seen as waiting for the vehicles the crane waits for, so a cycle through the crane is resolved. Results change
  only for models with `rail.crossings`.

- **Vehicles follow a riding element:** a team takes `followRiders` (*Follow Riding Elements*): a carrier bound for an
  element riding on a member (a crane's platform: `ridesOn` / `rideNodes`) goes to its place when it sets off, and under
  traffic control re-plans on its way to the new place when that member moves, instead of driving to the old place and on
  from there. New result `retargets` per member and team. Off by default: results unchanged.

- **Traffic zones:** the network takes `zones` (id, nodes, capacity; Unity: the network's *Zones*): a group of nodes — a
  station's loop, a lane link — holds at most that many vehicles. A vehicle enters only when there is room, with its body
  all in or nothing left behind, waits at the edge in `TRAFFIC_ZONE_WAIT` and holds the zone until its tail has left;
  deadlock avoidance takes the zone as one resource. Results `traffic.zone:<id>:<statistic>` (entries, waits, wait_total,
  occupancy_avg, occupancy_max); capacity a study factor `network:<id>.capacity`. None by default: results unchanged.
  A two-way stretch inside a zone of capacity 1 is no head-on risk: `simulean_validate` no longer warns about it. Give a
  zone a place to wait off the through lane (a dead-end aisle entered from a side node, with a way out of its own); see
  *Traffic Zones* in the docs for where zones help and what they cost.

- **Re-routing round closed level crossings:** a network team under traffic control takes `rerouteAtCrossings`
  (*Re-route Around Closed Crossings*) and `rerouteRetry`: a vehicle whose route meets a closed crossing — at its next
  step, or at a branch before it — takes the shortest way round that passes none, when it can go on it at once; with no
  way round it waits at the crossing and looks again when a crossing opens or closes (or after the retry time). New
  result `reroutes` per member and team. Deadlock avoidance's guarantee holds. Off by default: results unchanged.

- **Approaching before start:** a storage's work sequence takes `approachBeforeStart` (*Approach the next step while
  waiting*): a crane whose next step must wait (its platform full, its load not there yet) travels empty to where that
  step starts — the next bay — and waits there in `STARVED_VEHICLE`, instead of where its last step ended. A team takes
  `approachBeforeStart` too (*Approach Before Start*): any task given to a member that holds before its first travel is
  waited for at that travel's place. Off by default: results unchanged.
- **No stall at the speed slider's top:** above ×60 a frame of the clock keeps to a 40 ms budget and a model that cannot
  keep up drops the lag instead of catching it up (frames of 4–12 s on the showcases at ×100 000, now about 60 ms);
  paced mode and maximum speed cut their advance by the model's measured cost instead of a fixed slice. Results are
  unchanged; a whole run at that speed takes longer, as each frame's own cost is paid more often (a larger *Frame
  Budget (ms)* trades responsiveness back for speed). The optional runtime tools guide notes that Play at high speed runs about three times faster with the
  editor in *Release*.

- **Fewer false alarms in the view check:** a reaction's animation that ends just as its item leaves is no longer
  reported as cut short, and in fast detail mode (high speeds) cut animations and leaping hand-overs are not reported.
- **Views at high speed:** the clock advances before the views in each frame, so a conveyor lane or a crane's carry is
  drawn at the frame's own time (fast-forwarded, items were drawn one frame late: totes inside each other on a take-away,
  a false "jump" in the span check); and a body riding to the next element's take point waits on its own place (a
  turntable) while that element is full, instead of being drawn on top of the body at its entry.
- **The AMR warehouse showcase starts full:** its 120 pods stand in their cells at time 0 (the pod storage's initial
  contents, `initial_pods.csv`) instead of being put away by two supply sources during the warm-up; the results over
  the shift are the same (about 1 430 lines per hour).
- **Vehicles with a length:** a network team under traffic control with reserved nodes takes `vehicleLength` and
  `vehicleGap` (*Vehicle Length*, *Gap Between Vehicles*; a member's own `members[i].vehicleLength`): a vehicle holds
  every node behind it within its length plus the gap and gives each up as its tail clears it, so vehicles queue nose to
  tail instead of overlapping on nodes closer than they are long. Deadlock avoidance takes the bodies into account; its
  guarantee is unchanged, though fewer entries can be certified on a dense floor (`traffic.uncertified_entries`). Off by
  default: results unchanged.
- **Level crossings between vehicle lanes and a crane rail:** a rail team's `rail.crossings` (network nodes where a lane
  crosses the rail) and `rail.legs` (its members' legs, offsets along the rail; a member's own `members[i].legs`): a leg
  over a crossing closes it — the vehicles wait in `CROSSING_WAIT` —, and a crane whose move would bring a leg over a
  crossing a vehicle is on waits (`CROSSING_WAIT`) with the barrier down until it is clear. A vehicle never stops on a
  crossing: it enters one only with the way past it reserved. Off by default: results unchanged.
- **Cranes set loads down where they will rest, beside the point too:** a crane setting a box down on a buffer that
  rides on it (a quay crane's platform) lowers it onto the buffer's free socket at the platform's height instead of to
  the ground under it, and at a Combiner laying its parts *On Load* (a truck at a pickup lane) onto the main item's
  load; the head goes down over that place, and over the item where it lies when it picks one up. View only: results
  unchanged.
- **Boxes on a quay crane's platform travel with the crane:** a riding buffer's items follow the part of the crane's
  model that carries its sockets (the bridge moving along the rail), not only the crane's root.
- **Hand-overs lifted by a part of the crane:** a riding Queue's *Lifter part* (`rideLifter`, empty by default) names
  the part of the member's model that lifts the load in a drawn hand-over — the quay crane's new portal trolley
  (`StsCrane` › `PortalTrolley`, its ropes and spreader): it travels over the AGV's deck, lowers its spreader, carries the
  box to the platform and is hoisted clear. A handed-over load passes over the boxes already on the platform. View only.
- **A crane's load keeps its heading:** *Crane View* › *Load Keeps Heading* (`craneView.loadKeepsHeading`, off by
  default) keeps the heading a lifted load had wherever it is set down; a Combiner laying parts on its main item's load
  keeps a part's own heading. The Ports block preset turns it on for the stacking cranes, lays the pickup lane's box
  *On Load* on the truck's chassis and keeps the delivery lane's box on the truck until the crane lifts it.
- **`StsCrane` model:** a dual-trolley quay crane — a portal trolley with its spreader on two portal beams over the
  lashing platform.

- **A riding buffer's hand-over drawn as the crane's lift:** a Queue riding on a crane's sockets draws its carriers'
  hand-overs as a lift (*Hand-over*, `rideHandOver`: *Set Down* / *Pick Up* / *Both*, default *Off*) — the box rises
  from the AGV's deck to the platform over the unload time, so the AGV is seen to wait under the crane until it is up,
  and comes down to the deck over the load time. View only: results unchanged.
- **Container terminal: the layout as built.** `container_terminal` (and its scene) lays the ship's boxes on the library
  ship's own cell grid (bays, rows and tiers as the hull allows; the deckhouse and funnel slots; three hatch covers per
  bay) at its waterline on the berthing line; stacks each bay's covers in a hatch-cover lane on the quay under the crane;
  splits the quay cranes four bays each, working from the stern in step; gives the AGVs 14.5 m bodies, two lanes across
  the land rail at every bay (level crossings the cranes' legs close, the AGVs re-routed), two apron lanes and parking
  beside the racks; sets each yard half's drop point on a transfer place clear of the stacks; and backs the trucks into
  their lanes along the block, their roads timed on their paths. The StsCrane model keeps its legs 17.3 m clear with no
  member between them below 10 m (the AGVs cross the rail between them), its bogies running outward.
  The AGVs follow a crane's riding platform when the crane moves, and a crane waits for its next step at that step's
  bay. Baseline `container_terminal` regenerated on purpose. KPI changes over the 24 h call (the model's seed, the same engine): berth moves per hour 156 → 151, ship
  turn 19.2 → 19.8 h, AGV utilisation 56 → 65 %, quay cranes waiting for an AGV 10.7 → 11.4 %, rehandles per 100 yard
  moves 8.7 → 7.7, truck turn 44.9 → 44.3 min, forced deadlock resolutions 0 → 84 (a known limitation, in the model
  card: a 14.5 m body needs two nodes at once to step across a level crossing).
- **Container terminal: boxes coloured by shipping line.** Every box of `container_terminal`'s tables (bay plan, yard
  stock, delivery boxes) carries a fictitious shipping line (`line`) and `reefer`; the scene colours them with *Set Item
  Look* per line (grey the leasing pool, white the reefers) instead of by kind. Results unchanged.
- **Container terminal: an irregular yard.** `container_terminal` starts its blocks with stacks of 1 to 4 of irregular
  heights (a fixed hash of each stack's place; still 65 % full, exports of this call due first on top, never an export
  on an import) instead of flat layers. Seeded results change: rehandles per 100 yard moves 6.7 → 8.7, berth moves per
  hour 157 → 156; the baseline is regenerated.
- **Stacks drawn the right way up:** a Lifo lane of a storage (a container stack, a floor block) draws its newest load —
  the one taken out first — on top of the stack instead of on the ground, and a crane putting a load away lowers it onto
  the stack's top instead of through the stack to the lane's point (a storage view says where a load will rest:
  `IItemRestPlace`). View only: results unchanged.
- **Reactions that wait, hold and talk:** four new actions coordinate elements without new engine pieces. *Wait For
  Signal* pauses a reaction's remaining actions until a signal of an element or a team's members (or a message) meets a
  condition (`waited.id == item.id`), with an optional timeout; *Hold* / *Release Hold* keep a vehicle or a station
  where it is in its own state (`WAITING_HANDOVER`); *Send Message* sends a named message with a value, heard by the
  reactions listening to it (signal *Message*). A waiting reaction reports `waiting` and `timed_out`. Models without
  them give the same results as before.
- **Cranes on a rail drawn where they are:** a crane team's *Crane View* option *Follow Rail* (`craneView.followRail`,
  off by default) lets each travelling gantry's bridge run over the team's whole rail instead of the stretch of the
  points the team works at, so the quay cranes of one ship stand each over its own bays and the twin stacking cranes of
  a block run along it (turn the team so the cranes' runways lie along the rail). View only: results unchanged. A library crane model used as it is (`StsCrane`, `StackingCrane`) is driven
  as a travelling gantry.
- **Ports presets:** the quay cranes and the block's stacking cranes follow their rail (the block's crane team turned
  along it); the presets use the library's
  `StsCrane`, `StackingCrane`, `ContainerAgv` and charger models; the ship and the block's halves set *Put Away By
  Transport* as the reference model (off: the scene default is on, and the block deadlocked); the block's truck-lane
  points are named `Lane 01 Pickup Bay` / `Delivery Bay`, so no point shares an element's name in a copied block.
- **Model library import:** a baked model that arrives with its committed material (a fresh checkout, a merge) shows
  its material the first time, instead of white until reimported.
- **Container-terminal 3D models** in the library (`Art/Models/`), baked with three LODs and one material each: a
  ship-to-shore crane (`StsCrane`), an automated stacking crane (`StackingCrane`), a container AGV with a lifting
  deck (`ContainerAgv`) and its charger (`ContainerAgvCharger`), a 366 m container ship with 69 liftable hatch covers
  (`ContainerShip`), ISO containers `Container20` / `Container40` / `Container40HC` in six colours, container chassis
  (`ContainerChassis` combo, `ContainerChassis40` gooseneck, `ContainerChassis20`), a truck-gate lane
  (`TruckGate`) and a quay kit (`QuayKit`: quay edge, bollard, mast light, crane rail and stop, lashing cage,
  hatch-cover rests). Generic designs, no marks; their scripts and specs are in `Tools/Blender`.
- **Backing along a path:** a Delay drawn as a conveyor can run its path in reverse (`conveyor.reverse`, default
  off): the items travel from the path's last point to its first, facing the way it was drawn, so a truck is seen
  backing into its lane. View only: results unchanged.
- **Drive forward, then back in:** a conveyor path's *Back from* (`conveyor.backFrom`, default none) is a reversing
  point: the items drive forward up to that point of the path, then back along the rest facing the way they came, turned
  gradually — a truck driving past its lane and backing in. View only: results unchanged.
- **Riding buffers on the crane's own places:** a Queue riding on a crane draws its items on named sockets of the
  crane's model (*Ride Sockets*, `rideSockets`, default none), following it — a quay crane's two platforms each on
  their own `BackreachSlot_*` instead of in each other. View only: results unchanged.
- **Reactions on a team's members:** a reaction can listen to every member of a resource team (*When ▸ Team members*,
  `sourceTeam`). The members signal **Loading** and **Unloading** (a vehicle, crane or carrier starts to load / set down
  an item; `signal.stay` = its time), their state changes and stops; a view-only reaction animates the member's own
  parts — a lifting AGV's deck up while it loads, down while it unloads.
- **Crane views:** a team's *Crane View* options keep a travelling gantry modelled to size (`fixedGeometry`: never
  resized or turned, its bridge running along the quay over the stretch its points need), limit the trolley's travel
  (`trolleyRange` in the model's frame, e.g. a quay crane's −31.25 … 77.25 m: back-reach to outreach, the sea on +X) and turn a part while the crane stands idle
  (a quay crane's boom raised after 10 minutes without work). Off by default.
- **Ports pack** (Library ▸ Ports, `simulean_types pack=Ports`): *Container Ship*, *STS Crane*, *Quay Sequence*,
  *Container AGV Fleet*, *Container AGV Charger*, *ASC Block*, *Truck Gate* and *Truck Appointments* — an automated container
  terminal from existing elements, with the values of the reference model `container_terminal` (synthetic data).
- **Rails and lane grids in a scene:** a Resource Team's *Use Rail* (axis, gap, ends) and its members' zones, and a
  Storage System's *Lane Grids* and *Lane Points*, until now set only in code, are on the components; positions are
  measured from the object, so a block or a crane row keeps them wherever it is placed.
- `simulean_types pack=… offset=…`: a pack listing past the answer limit names its next page (`next`), so every entry is
  read whole a page at a time. An Axes team's members start at their own home nodes (twin cranes on one rail).
- **A list's default order is a study factor:** `list:Orders.orderBy` (a field or expression; empty = first in first out,
  `pushTime` descending = last in first out) and `list:Orders.descending`.
- **Traffic patience is configurable:** the transport network's *Traffic Patience* (`network:network.trafficPatience`)
  says how long vehicles avoiding deadlocks wait for one standing with no end in sight; 0, as before, waits for good.
- **Discrete distributions:** any distribution field takes values with weights, `Discrete~1:0.6~2:0.3~5:0.1` (a lot
  size, a rounded time; in the inspector one line `1:0.6; 2:0.3; 5:0.1`), and `simulean_fit` answers the data's own
  discrete distribution when it has at most 20 distinct values. Existing models draw the same numbers as before.
- **The HUD in Play for agents:** `simulean_capture screen=true` captures the Game view as the user sees it (the
  runtime HUD and overlays included), and `simulean_hud_interact` selects an object, opens a top-bar menu or a workspace
  and answers what the HUD shows.
- **Clock speed changes:** changing the speed while a run plays (HUD buttons, a Speed Profile, a Recorder shot) no
  longer freezes the run for a moment when slowing down, nor jumps when speeding up.
- **Recorder:** a shot can set the clock's speed while it lasts (`clockSpeed` of `simulean_record_shot`, the shot's
  *Speed* field); the take's speed comes back with the next shot without one.
- **Experiment designs:** a study's `design` picks its scenarios from the factors without the full factorial —
  `fractional[:III|IV|V]` (a two-level fractional factorial for screening) or `lhs:n` (a Latin hypercube over each
  factor's range).
- **Agenda KPIs:** an agenda's statistics (slots, no-shows, cancellations, lead times, the booking horizon) can be shown
  as live KPI tiles; they were only in the run's results before.
- **Tooltips:** every inspector field of the element and tool components now has a tooltip.
- **Rail zones:** a resource team's members can share one rail (`rail.axis`, `rail.gap`, ends `rail.from` / `rail.to`,
  per member `members[i].zoneFrom` / `zoneTo`; Axes or Straight travel) — two stacking cranes on one block, the quay
  cranes along one ship. They never pass or come closer than the gap: a move waits for the stretch it sweeps in the new
  state `ZONE_WAIT` (busy), a free neighbour in the way drives aside, the oldest waiting move goes first, and with
  `rail.assignByZone` (default on) a member gets only the work inside its zone.
- **Storage lane grids and lane points:** `laneGrids[i]` lays out a block of lanes in one record (counts, pitches, yaw,
  an id pattern such as `B{z:2}R{x:2}`), and `lanePoints = true` gives every lane without a node its own point, so an
  axes or straight crane goes to each lane with no Transport Node per lane.

- A Storage System can start the run with stock in it: `contentsFrom` names a data table with one row per load (its
  `lane`, its `position` in the lane — 1 = stored first, the bottom tier —, its `type`, and label columns), e.g. a
  ship's bay plan or a yard's stock at time 0. The loads count as input and content from time 0; a table that does not
  fit the lanes (unknown lane, position past the places, too many loads) is refused naming the rows.
  `simulean_load_table object=<storage> file=…` loads one; a study or experiment compares stocks with files as levels
  (`Storage.contentsFrom=A.csv|B.csv`).
- The SimuLean window shows the SimuLean icon on its tab and the wordmark above its tabs (the dark or light one, by the
  editor's skin).
- The repository has a social preview image (`docs/brand/simulean-social-preview.png`, 1280 × 640): the wordmark and
  the project's one-line description.
- A storage served by cranes can follow a **work sequence**: a data table of retrieve / store / relocate / pause steps
  per member of its transport team (a quay crane's discharge and load list), worked in order, with optional **dual
  cycling** (a discharge and a load in one crane cycle) and a **look-ahead** that asks other storages for the next loads.
  A crane that waits for a vehicle shows the new resource state `STARVED_VEHICLE` (not utilisation); the storage reports
  `moves`, `dual_cycles`, `hatch_moves` and `ship_turn`. Keys `workSequence`, `sequenceLabel`, `dualCycle`, `lookAhead`,
  `lookAheadFrom`. Reference model `quay_work_sequence`. On cranes sharing a rail with zones (`rail.assignByZone`), a
  step outside its crane's zone is refused naming the step and the crane — at the build when it names the lane, when it
  starts otherwise.
- `StorageSystem.Relocate(item, lane)` moves a stored load to another lane (its blockers re-homed first), counted as a
  relocation.
- A Queue or a Length-Limited Queue can **ride on a crane** (`ridesOn`, `rideNodes`): carriers drop and take its items at
  the place nearest to that member, and drive on when it moved meanwhile.
- A team's request order and assignment rules can read the request's load and destination: `item.x`, `destination.x`
  (e.g. `|destination.content`: the emptiest destination first).
- A new reference model, `container_terminal`, is an automated container terminal working one ship call of 3 000
  moves: a ship started from its bay plan and worked by a stowage plan, six quay cranes on one rail with platforms
  riding on them, 16 lifting AGVs under traffic with batteries, ten yard blocks with twin stacking cranes and a truck
  gate by appointment. Its full call runs on demand with and without dual cycling (`container_terminal_24h`,
  `container_terminal_24h_dual`).
- Fixed: a quay crane working a storage fed by several elements (a platform riding on each crane) took its store loads
  at the storage's location instead of at its own platform (the reference model `quay_work_sequence`'s turn changes
  from 557 to 580 s).
- The refusal of a study with too many scenarios names the designs that reduce it (`design=fractional`,
  `design=lhs:n`); it said there were none.

## 1.4.0 — 2026-11-29

Two showcase models, an automotive plant and an AMR goods-to-person warehouse, with the engine and view pieces they
needed, and the example scenes reorganised into tutorials, showcases and packs.

**Breaking changes**

- **The example scenes are reorganised.** The showcases (`AMR_Warehouse`, `Automotive_Plant`) are in
  `Assets/Scenes/Showcases/`. The tutorials are in `Assets/Scenes/Tutorials/`, numbered in reading order:
  `01_MM1` (was `Validation/MM1`), `02_ChoiceLogic` (was `ChoiceLogicDemo`), `03_Reactions` (was `ReactionsDemo`),
  `04_Lists` (was `ListsDemo`) and `05_Workshop` (was `LibraryExamples/Workshop_Advanced`). The sector packs' examples
  are in `Assets/Scenes/Packs/` (`Hospital_Emergency`, `Shipyard_Library`). `Assembly_Kitting`, `Factory_3DModels`,
  `Setup_Changeover`, `Warehouse_ToLine` and `Workshop_Resources` are removed, with their rebuild menus: the
  showcases and the tutorials cover what they showed (the reference model `warehouse_to_line` stays). A copy made
  from an example keeps working; open the examples from their new folders. The SimuLean window lists the tutorials
  first, then the showcases and the packs.
- **Kit sockets and parts lost their `.001` suffix**: the dip tank exit's `Path_1` / `Path_2`, the overhead hanger's
  `BodySocket`, the turntable's and the oven door / window modules' `SkidSocket`, the block workspace's `BlockSocket`
  and the building kit door's `Leaf`. A field that names one of them with the suffix must drop it.
- **The runtime HUD replaces the dashboard window and the old inspector window.** The dashboard's charts show in the
  HUD's charts strip; its window, corner and columns settings are gone (nothing to set). The selection drawer keeps
  the inspector's settings and contributors.
- **Large studies are refused before they start**: over 10,000 scenarios or 100,000 runs (a search: one iteration's
  runs). Raise `maxScenarios` / `maxRuns` (commands, study file, Experimenter, SimuLean window ▸ Settings) on purpose.
- **Seeded results change** for existing models that use any of these (fixes; re-run comparisons and baselines):
  - an admission condition that reads an element's content or a list (it is now checked again when they change);
  - a conveyor (Length-Limited Lane with a speed) offered items closer than an item length + the gap;
  - a warm-up with a storage system, pick face, base-stock replenisher, call-off point or a paced line's call-off
    orders (their counters now restart at the warm-up);
  - a pass-through storage whose output is carried (all due loads are offered at once);
  - a Picking Station with a transport (its stock and returns ports are now carried ends);
  - a Grid team serving an element without a location node (members now travel to it);
  - member homes or parking nodes on a straight-travel team (they were ignored).

**Agent interface**
- The layout and the views as text: `simulean_model section=layout` / `section=view` report overlaps, floating objects,
  items not drawn, pose jumps, askew containers…; `simulean_capture at= until= check=true` checks a moment or a span.
- Layout by parameters: `simulean_move action=arrange`, `near= side= gap=`, `rotY=`, rows; `simulean_place_model
  action=dress` (hall, doors, crane runway, decoration by role), placeholder boxes, `action=check` (a 3D model's size,
  sockets, LODs); `hiddenParts` on stations and placed models.
- Presenting: `simulean_view`, contact sheets, whole shot lists, an automatic tour, tracking shots (`follow=`), per-shot
  `views=`, `hud`, `kpis` and an end card; `simulean_hud` sets and reads the runtime HUD.
- Studies: counted before they are enumerated; network capacities and `Expression` distributions as factors; runs write
  their state timeline and job trace and compare with a recorded history (`compare=`).
- Reading a model: `simulean_vocabulary section=statistics`, one list item in `simulean_params`, paged `simulean_types`,
  `param('Element', 'key')` and `worktime(a, b)` in expressions, `Owner.Port` paths, more statistics as KPI paths.
- Examples kept apart from copies (`maintain=true`), missing prefabs removed and warned about, clearer answers; agent
  guide topics for presenting, replaying a history and the goods-to-person warehouse.

**Engine**
- Traffic on transport networks: node and track capacities with node reservation, `trafficDeadlocks = Avoid` with a
  certified check, `speedLoaded`, `turnTime`, a `segments` table, traffic statistics as study metrics and KPIs; large
  networks 1.7–3.3× faster.
- Fleets: `assignment` (`TaskFirst`, `ResourceFirst`, `Batch`) and `IAssignmentRule`; member homes, shared parking,
  `parkWhenIdle`; batteries and chargers (`energy`); carriers that stay with their load (`transportBy.release =
  WhenItemLeaves`); distance and energy results.
- Goods-to-person: storage lane scores (`placementScore`, `retrievalScore`, `scorePulls`), several I/O points,
  `deliverToLane`; Picking Station source containers with faces, calls (`callAhead`, `callOrdersAhead`), a put wall of
  open orders (`openOrders`); `pullsInTransit`; storage and picking results.
- Car plants: the Resequencing Bank (planned sequence or colour runs, `minStock`, `laneTravelTime`, a crane team);
  paced line stations worked by operators (`workTime`, `operators`, `crew`).
- Elements: a Delay's `Capacity`, a Source's `itemsPerArrival`, a conveyor's `moveUpAtSpeed`; a tugger train loads rack
  bins at their locations; dynamic milk runs no longer hang.
- Model KPIs (`kpis`), KPI display records (`KpiDisplay`), KPIs in time series, 95th percentiles, `utilization_onshift`.
- Logic and calendar: view-only or model reactions with new signals (*Process Started*, *Item Ready*, *Item Blocked*,
  *Indexed*); a job's named crew (`processBy.crew`); dated extra shift windows (`extraWindows`).

**Unity**
- A new runtime HUD: KPI tiles with targets and trends, stations ranked by how much they constrain the flow, queues,
  teams, downtime, a selection drawer, data tables, charts, run settings and a headless run, presets and themes.
- Visual reactions: view-only actions (*Move Item*, *Turn Item*, *Animate Part*, *Attach Item*, *Set Item Model*…)
  drawn as timed chains in model time on every element view; the core element views keep their plain layouts.
- Item views: a Delay drawn as a conveyor, colour bank lanes drawn as conveyors, item carriers, item look variants,
  carried loads that keep their heading; walk grids baked from the scene's models, people and forklifts on the floor.
- *Network Floor Markings* and a *Congestion Heat Map*; Recorder takes with the runtime HUD and an end card, playing by
  hand no longer records; the *Showcase Look* tool, soft shadows, more natural people.
- View fixes: pods and containers on their robot and square to the operator, tugger trailers, Separator copies, crane
  set-downs, turntable decks, ride-ins without jumps, mouse-wheel zoom in players, pen / touch input, faster views.

**Project**
- The showcases *Automotive Plant* and *AMR Warehouse* (36 robots, 120 pods, six put-wall stations), each with its
  model card, a Recorder tour and a reference model (`automotive_plant`, `amr_warehouse`).
- The Automotive pack (hidden by default), goods-to-person presets in the Warehousing pack, *Transfer Conveyor* (Core)
  and *Line-Side Rack* (Manufacturing); new 3D models for car plants and goods-to-person warehouses.
- The Blender pipeline checks a model against its spec (`--look`, `--baked`); the README shows the showcases;
  SimuLean is archived on Zenodo with each release; `CONTRIBUTING.md`.

**Code and tests**
- The test gate runs on Windows, macOS and Linux, and CI runs the standalone suites on the three systems.

<details>
<summary>All changes in detail</summary>

- **KPI tiles say "warming up" until the warm-up ends.** Before a model's warm-up time the statistics still count the
  start-up, so a KPI over the observed time (a rate divided by the time since the warm-up) showed large negative values
  on the runtime HUD and in video takes. Every tile now shows *warming up* (no value, status or trend) until the
  warm-up's end, and values from then on; `simulean_hud` reports `warmingUp` per tile. Presentation only: results,
  studies and exports are unchanged.
- **A colour bank can keep a stock to sort from.** New *Min Stock* (`minStock`, 0 by default) on a Resequencing Bank
  with *Group Runs*: a new colour run starts only once the bank holds that many bodies (or is full, or a front has waited
  *Max Wait*); the run of the last colour goes on below it. Without it a bank before a booth faster than its arrivals
  stays nearly empty and colours barely group. New *Spread Over Empty Lanes* (`spreadEmptyLanes`, off by default): a body
  that needs an empty lane takes the one empty the longest instead of always the first. The bank reports the bodies per
  lane (`lane_entries:0`, `lane_entries:1`…). The automotive plant's Paint Queue keeps a stock of six and spreads: about
  160 colour changes a shift instead of 234, about 0.9 jobs/h fewer and 2–3 more bodies in progress (see the model card).
- **The automotive plant's bodies ride a conveyor into the body shop.** *Body In* was a plain queue: with Weld 1 free a
  body reached it in no time and the rail showed bodies only when they piled up. It is now a skid conveyor (30 m at
  0.5 m/s, five bodies, rolling up at its speed) from the order release to Weld 1's entry: each body rides about a minute
  to the cell.
- **The colour bank's lane fronts reach the paint booth over a cross transfer.** Bodies in the lanes not in line with
  the booth used to ride to it across the floor. The automotive plant now has a *Booth Transfer* in front of the lane
  heads (a one-body Multi-Server, 24 s, its strands of skid roller beds): the bank releases a front onto it, it rolls
  forward off its lane and across to the booth's axis, and the booth takes it straight in; the booth stands 6.2 m
  further on and its outfeed conveyor is shorter (19.2 m, the same transfer time). Results change slightly (see the
  model card).
- **A tugger train loads a rack's bins at their locations.** A storage set to deliver to the lane (`deliverToLane`)
  whose output is a milk run now keeps each released bin at its location until the train loads it, as it already did
  for a transport team on the connection; before, its own team carried every bin back to the I/O point, where they
  piled up. The automotive plant's supermarket is now shelving of 40 one-bin locations beside the tugger depot, filled
  by the pickers carrying each bin from their station; its trucks are called off only while the inbound rack has room
  for a load (two reactions stop and resume them), so loads no longer wait at the dock and in front of a full rack.
  The floor row of waiting loads in front of a storage's I/O point is removed (`ioRowOffset`). Seeded results of a
  storage delivering to the lane into a milk run change.
- **A walking person stays on the floor at a shelf level.** An operator walking straight to or from a shelf location (a
  storage lane's automatic point) walked up into the air; it now stays on the floor of its home point and reaches up.
  Other raised points keep their height. View only.
- **A person picks from the aisle, not from inside the shelf.** A storage's new *Lane Access Offset* moves the automatic
  points of its lanes that far along its Z, to the side it is reached from (0, the default, keeps them at the lanes: a
  stacker crane). The automotive plant's pickers now stand behind the supermarket shelving. Travel distances change.
- **A conveyor's standing items can roll up at its speed.** New *Accumulated items move up at the speed*
  (`moveUpAtSpeed`, off by default) on a Length-Limited Queue with a speed: when the item ahead leaves, the one standing
  behind it travels the freed distance at the conveyor's speed and may leave only once it reaches the end; off, it was
  at the exit at once (and drawn jumping a pitch). Seeded results change only where it is switched on. The last body
  rolling up keeps the entry covered until it is a body length and the gap past it, so the next body no longer comes
  in on top of it. A body still travelling that has caught up with the one ahead rolls on from its place too: it snapped to
  the exit and left at once (the automotive plant's line buffer drew it inside the body riding into the line).
- **Playing a scene by hand no longer records a video.** A Recorder is now placed with its component switched off, and
  the example scenes ship theirs off: before, an enabled Recorder turned every Play into a take — the clock slowed down
  as it neared the Recorder's start time, stopped there while frames were written to `Recordings/`, then went on. A
  take from `simulean_record_start` still switches it on for its Play; tick the component to record by hand.
- **The automotive plant's body store takes bodies along its aisle.** A *Store Turntable* at the end of the store
  infeed, in the crane's aisle, turns each body (it came in across the aisle) to lie along it, as the compartments hold
  it, and the store crane takes it from there; before, the crane carried it across and it snapped round in its
  compartment. The paint colour now shows when the booth's process ends, the body still inside it (it showed on
  entering the booth), BIW Conveyor 1 starts at Weld 8's exit and Weld 8 rides each body in. Results change slightly
  (see the model card).
- **A colour bank's lane no longer rolls a body into the one that has just left it.** A Resequencing Bank drawn as
  conveyor lanes (`laneView = Conveyor`) kept the next body a pitch behind the bodies on the lane only: a released front
  that its receiver still drew at the lane head (a transfer waiting for the station ahead to clear) had the next body
  roll into it. The lane now keeps its next body a pitch behind a body that left until the receiver has moved it a
  pitch on or off the lane. View only.
- **A resequencing bank's lanes can take time to roll down.** New *Lane travel time* (`laneTravelTime`, default 0): the
  front the release rule chooses leaves only that long after it came in, so a body that finds its lane empty no longer
  crosses the whole bank at once.
- **A conveyor is aimed at its entry.** A reaction's `Next.Take` and a ride-in onto a Length-Limited Queue now aim where
  it draws an item that comes in (its entry; with no speed, the tail of its accumulation), not its middle.
- **The automotive plant's turntables roll their bodies off themselves.** The seven turntables that hand a body to a
  conveyor or another turntable take 28 s (were 12): they roll the body on, turn it and roll it off to the next element,
  so a deck frees only once its body has left it, and turn the empty deck back when it has gone. The Bank Conveyor,
  shorter than a body, is replaced by a roll across from one bank turntable to the other; the colour bank's lanes take
  42 s to roll down; every conveyor moves its standing bodies up at its speed. Results change slightly (see the model
  card); the baseline of the reference model `automotive_plant` changes.
- **The HUD updates its panels in place.** Every half-second refresh rebuilt every panel, tile and row, a 20–40 ms frame;
  it now keeps them and changes only their texts, colours and bars, adding or removing rows when their number changes.
- **The SimuLean window no longer repaints at every hierarchy change in Play.** A run creating and destroying items
  repainted it every frame (4–20 ms); in Play it now repaints at most once a second for them.
- **A reaction's statistics are KPI display paths** (`reaction:Id.fired`, `reaction:Id.not_met`), as they are study
  metrics.

- **A turntable's deck never turns under a body still on it.** A body leaving a Skid Turntable rolls off on the conveyor
  after it, its rear over the deck for a while; the deck used to turn back as soon as the body had left, under it, and
  the next body could ride on at an angle to the deck. The *Skid Turntable* preset now has one reaction: the next body
  rides on once the deck is clear, the deck turning back with it, then deck and body turn together; the deck stays
  turned between bodies. The automotive plant's turntables (and its second repaint turntable, which had no turn) follow
  it. View only: results unchanged.
- **A forklift on a walk grid stays on the floor.** Driving to a pallet rack's upper level, a grid vehicle rose to the
  level's height and drove through the air; it now drives and stands on the grid's floor and lifts its forks to the
  level. Travel times are unchanged (they were floor distances already).
- **The Automotive pack's *Skid Transfer Conveyor* preset is removed.** Bodies between two areas ride *Skid Conveyors*
  and *Skid Turntables*, each with its own blocking; the general *Transfer Conveyor* (Core) stays.

- **Colour bank lanes roll their bodies.** A Resequencing Bank can draw its lanes as conveyors (*Lane View* = Conveyor,
  view only, results unchanged): a body rolls on to its place at the *Lane Speed* when its lane moves up instead of
  jumping a pitch, and comes in square to the lanes — along them to a transfer behind the tail, across to its lane, into
  it — never diagonally. The new Automotive *Colour Bank* preset (4 roller-bed lanes of 4, colour runs of up to 10)
  draws it so. A ride-in can now come in square to its element too (Move Item with motion *Square*: across the element's
  flow onto the place's line, then along it), so a body leaves a bank lane straight into the booth.
- **A crane's load is set down where it is set down.** In a fast run a stacker crane could leave the body it was
  unloading metres back along the aisle; it is now drawn at its compartment or outfeed from the first frame past the
  set-down.
- **A Skid Conveyor placed at its default length gets its roller beds** (before, only after its length was changed).
- **Faster storage views.** A rack lays out again only the lanes whose loads changed, and a crane measures a carried
  load once, not every frame.

- **Colour sorting in the Resequencing Bank.** A new *Release Rule* (`releaseRule`): *Sequence* (the default, unchanged)
  restores the planned order; *Group Runs* forms blocks of one colour before a paint booth — whenever the next element
  takes a body, the bank sends the colour of the last body again up to *Max Run* bodies (`maxRun`, 0 = no limit), else
  the colour with the longest run at its lane fronts; a body that has waited *Max Wait* at its lane front goes first.
  With *Same Group Tail* an arriving body starts a new lane before it mixes colours.
- **A pass-through rack feeds a milk run.** A storage set to release its loads after the dwell (a carton flow rack)
  offered a milk run one bin at a time, so each tour carried one bin and a train waiting for a full load never left —
  the line starved. Carriers (a milk run, a transport team on the connection) are now offered every due load at once;
  each keeps its place in the rack until it is loaded. Seeded results of a pass-through storage whose output is carried
  change; a plain connection is unchanged.

- **Dynamic milk runs no longer hang the run.** A Milk Run with dynamic tours whose flows start at origins listed in no
  stop's pick-ups (the layout of fixed tours) called the train to the depot for those carriers but never loaded them, so
  the run never returned. The train now loads them at the depot; and a train that cannot serve the request it chose at
  the stop it is at waits for the next change (a new carrier, room at a destination, a delivery) instead of choosing it
  again at the same time.
- **Ride-ins end on their place.** A ride-in to a station's work socket that the item before is still drawn on (the
  conveyor after the station keeps it there while it is blocked) now starts at the latest when the ride still fits the
  body's stay, so the body is in the station before it leaves; before, it stayed where it was for the whole stay and
  then jumped onto the next conveyor. A ride-in onto a moving conveyor (Move Item to `MySlot` on a Length-Limited Lane
  with a speed) follows the body's place as the lane carries it and ends on it, without the jump at the end or the
  over-long ride.
- **New items face the way they travel.** A source turns each new item to its flow (its front along the source's +X),
  so a body that goes straight into a station no longer stands sideways in it. A ride-in onto a moving conveyor stays on
  the body's place in fast visual detail too (before, the body stood still while the lane moved its place on, then
  jumped), and a ride drawn whole within one frame of a fast run is no longer reported as a jump.
- **The body store's crane is a resource.** The Automotive *Selectivity Bank* preset gives the bank its stacker crane as
  a team of one (the new *Body Store Crane* preset: the body store crane model, 3 m/s, 6 s to take or set down a body):
  the bank's retrieval and the put-away from an infeed lane of one body are transports by the crane, so its travel and
  fork times are model time — it can limit the flow, and its utilisation is in the results. The crane takes and sets
  down each body at its own compartment: a Resequencing Bank whose slots are points of the model (`slotNodes`, added
  when a team travelling between points carries its items) sends the crane to each body's place, chosen when the crane
  sets off, and keeps its turn in its lane; a released body waits in its compartment for the crane. The preset adds the
  points `Store Infeed` / `Store Outfeed`: make the infeed lane's capacity 1, its Location `Store Infeed` and its
  transport the crane team, and the outfeed's Location `Store Outfeed`. A Resequencing Bank can now carry its output by
  a team (`transportBy`).

- **Skid conveyors and turntables for car bodies.** Two Automotive presets build a transfer from real elements: the
  *Skid Conveyor* (a conveyor lane drawn as the skid roller beds, which follow the lane's length when it changes) and
  the *Skid Turntable* (a one-body Multi-Server on the turntable model whose deck turns the body 90° and turns back once
  it has left; a body on the table keeps the conveyor before it waiting). The *Curing Oven* lays rails across the gap
  between its two turning chambers. The *Automotive Plant* example joins its areas with them instead of single transfer
  delays: two turns into the dip tank, the paint queue's turntable where the repaints join, an inspection turntable that
  holds a defective body back until sanding has room, and one infeed lane at the body store's crane, which moves one
  axis at a time.
- **The speed controls work while a Recorder drives the clock to its start.** In a scene with a Recorder whose take
  starts later in the run, the run raced towards that moment and the HUD's speed buttons, slider and + / − keys had no
  effect: the approach set its own speed again every frame. A speed the user picks now applies on the next frame; the
  run still goes on to the take's start at that speed, and the take and the clock afterwards keep it.
- **Seats fitted where they belong.** The `CarBody` has seat sockets on its cabin floor — `SeatSocket` (the front row's
  centre), `SeatSocket_FL` / `SeatSocket_FR` (driver behind the steering wheel, passenger) and `SeatSocket_R` (the rear
  bench) — and the new `JisSeats/SeatSet` model shows one car's seats as fitted (both front seats, the driver's
  mirrored, and the rear bench, sized to the cabin). The Automotive *Final Assembly Line* preset's *Seats* station
  shows it on `SeatSocket` instead of a single seat in the middle of the cabin.

- **Visual reactions hand items over without jumps.** A carry-out whose item has already moved on carries it to where
  the element it is in now draws it. A ride-in to a station's work socket waits
  until the body before has cleared it, and a body leaving a station onto a conveyor rides out through the
  station's exit. A turn alongside a move timed by a speed turns over the move (a 0.75 m/s ride-in no longer took four
  minutes). A Selectivity Bank placed by a refused or validate-only `simulean_apply` no longer stays in the scene.
  A ride-in follows its slot when the queue moves up meanwhile; a body leaving a station rides out at least 1 m/s.

- **Visual layer fixes.** A visual reaction on a Combiner (a palletizer) now sees the components entering it: its
  *Item Entered* also fires for each case coming in on a component input, so a reaction can move a case. A visual
  reaction's places resolve as the element's own (its station model first), so a decoration model placed under an
  element (a second booth beside a paint booth) no longer lends it its `WorkSocket`. A Delay drawn as a conveyor takes
  an item from wherever it was left (a reaction stopped it half-way in the element before), riding it onto its path
  instead of placing it there at once. A conveyor view's frame no longer allocates memory.

- **Hand-overs where the items are; parts that move to a place.** A reaction's `Exit` on a paced line is its last
  pitch, at the vehicle's bottom (a skillet's root, a hanging vehicle's own height), and its entry its first pitch. The
  framing station model has a `WorkSocket` on its roller bed and an `EntrySocket` / `ExitSocket`; the paint tunnel's are
  moved out, 5.2 m from the work place, so a body handed over there no longer overlaps the one inside; the inspection
  station model has an `EntrySocket` and an `ExitSocket` at its belt's ends. The Automotive *Selectivity Bank* draws the
  bank as a high-bay body store under the element — a bay per lane, its 8 compartments the lane's places, an infeed and
  an outfeed (`EntrySocket` / `ExitSocket`) — whose crane is a resource (above). Visual reactions can move a part along
  its own axis to a place (*Translate* with a place and no amount: a lift reaching an item's slot), send a part back to
  its rest pose (place `Rest`), and a part's `MySlot` is the item's own slot. The body store crane's lift is pivoted at
  the forks' seat.

- A palletizer's waiting cases keep their places on the infeed while a visual reaction moves the case ahead of them;
  they close up only once it has gone, and the arm picks a case a reaction was moving where it was drawn.

- **Visual reactions drive items on every element.** Every element view where items stay — Paced Line, Combiner,
  Assembly Station, Separator, Resequencing Bank, Length-Limited Queue, Picking Station, Pick Face, Line-Side Unpacker,
  Storage System and Storage Rack, Call-Off Point, Sequencing Station, Stacker and Erection Dock, besides the Queue,
  Delay, Agenda and Multi-Server — leaves an item a visual reaction draws to it, and places it again when the reaction
  lets it go,
  so a lift can carry a body to its compartment in a resequencing bank or a vehicle ride onto a paced line's first pitch;
  `MySlot` is a paced line's pitch and a bank's compartment. Without visual reactions they draw as before; the run-start
  warning for elements that did not leave their items to the reactions is gone.

- **A Delay drawn as a conveyor.** A Delay's new *Item View* (view only: same element, settings,
  statistics and results; not a study factor) hands its drawing to a derived view. *Conveyor*: the items travel one
  behind the other, in the order they came, along a path through the element's own model — its kit pieces' `Path_n`
  points in the order the pieces are chained (a U-turn works), then its waypoints —, as far as their stay, a gap apart,
  queuing at a blocked exit and catching up (at most twice their pace) when it frees, facing the way they go; a piece
  with a `Table` part (a curing oven's turning chamber, a skid turntable) turns them: the table meets the item aligned,
  item and table turn, the item rolls off and the table returns, one item per table. An item comes in from where it was
  drawn, without a jump. Set with `simulean_add_element itemView=` or `simulean_set key=itemView` (and `conveyor.*`).
- **The core element views keep their plain layouts.** Item motions made for one kind of plant are no longer part of
  the core element views: a Delay lays its items out as a queue's (no *Item Motion* / path, *Path Ends*, waypoints,
  turntables, ride-in), a queue's items jump to a freed place (no *Move Up Speed*), a Multi-Server places its items in
  its slots (no *Ride-in speed*, no turn to the flow), and a paced line's entering vehicle rides in from the pitch
  before the start as before. The general fixes stay: a paced line's index motion lasts a share of the takt (not of a
  stop), a pitched item is measured upright when placed, a Multi-Server measures each item once and leaves an item a
  team member carries to it. Scenes that set those fields keep the plain layouts; motions made for one kind of
  element come back as specialised library assets. The view check's *StoodStill* (paced items on a path) is gone with them.
- **Visual reactions.** New signals for reactions: *Process Started* (a station started an item's process; `signal.stay`
  = its duration), *Item Ready* (a Delay's item reached its time), *Item Blocked* (an item ready but refused, once per
  item) and *Indexed* (a Paced Line moved on, once per vehicle, with `signal.pitch`); an entry into a Delay, a
  Multi-Server, a single-job station or a Paced Line carries `signal.stay`. New view-only actions: *Move Item* (to a
  place of the element's model, straight or through `Path_*` waypoints), *Turn Item*, *Animate Part* (rotate / translate
  a named node, eased, with a return), *Attach* / *Detach Item*, *Show* / *Hide Part* and *Effect*, each timed in seconds,
  as a fraction of the stay, by a speed or for the rest, run in order or alongside the previous one. A reaction is now
  either view only or a model reaction (a mix is refused at build); a view-only reaction never schedules an event of
  its own (it still runs after a model reaction built before it on the same signal), so the model's results and event
  counts are identical with or without it, and its visual actions are absent
  from headless runs and never study factors. The logic report lists them as view only; a part or place the element's
  model lacks is warned at the run's start with the model's names.
- Library models that visual reactions drive expose a node contract, listed in each script's header and checked by
  `ModelNodeNameTests`: the dip-tank modules and curing-oven modules have a `Path_1` (the run's path is the pieces'
  `Path_*` joined in piece order), the skid turntable a `WorkSocket` on its turning `Table`, the paint booth `EntrySocket` / `ExitSocket`, and the body store's bay places are `Slot_1`..`Slot_8`
  (wall A bottom up, then wall B; they were `Slot_L<n>_A` / `_B`). New curing-oven piece `Oven_Turn`: a turning chamber
  with a skid turntable (`Table`, `WorkSocket`, `Path_1` at the corner, `Roof`); two make a U-turn whose rows are 6.2 m
  apart. `reexport_kit.py` adds or renames such nodes without a bake (`--socket`, `--rename`).
- **The 3D view draws the visual reactions.** In a scene run, each firing of a reaction of visual actions becomes a
  timed chain drawn in model time: fixed durations first, fractions scaled into the stay, *Rest* the remainder, a chain
  longer than the stay compressed to fit; paused, it stands still; faster, it keeps to model time (a speed lasts at least
  a moment on screen); in fast detail mode each action jumps to its end. A part (a turntable, a lift) carries one item
  at a time: the next item's step on it waits until it is free. The model wins: an item that leaves before its chain
  ends is let go where it is drawn; a chain on an item's exit carries it on for a moment. An item a chain has drawn stays
  where it was left (blocked, it holds there) until it leaves, unless the chain ends with *Move Item* to `MySlot`, which
  hands it back to the element's own view. The element views place no item a chain is drawing and draw exactly as before
  when the model has no visual reaction. The **ride-in** is a recipe, not a default: a reaction on the element's *Item
  Entered* with *Move Item* to `MySlot` at a speed (`VisualRecipes.RideIn`). The view check (`simulean_model
  section=view`, `simulean_capture at= check=true`, over a span with `until=`) reports what the drawing met: a **pose
  jump** at a hand-over, an item that left **late** for its chain, a **part shared** by two items, a chain **compressed**
  into its stay.
- **Automotive pack** in the Library (hidden by default; `simulean_types pack=Automotive`): *Dip Tank* and *Curing Oven*
  (Delays drawn with the kit they place, roofs open; the dip tank holds what its kit takes a skid gap apart), *Body Paint Booth* (paint tunnel with roof and glazing hidden, a setup on a colour change and a reaction that
  paints each body as it enters) and *Paint Inspection*, *Body Buffer* (bodies put on skids) and *Line Buffer*, *Final Assembly Line* (20 positions, takt 60 s, six stations, skillets and hangers, fitted
  parts hidden in the body), *Part Sequencer* and *Selectivity Bank* — the settings of the automotive plant example. New
  general presets beside it: *Transfer Conveyor* (Core: a Delay with a transfer time and a capacity) and
  *Line-Side Rack* (Manufacturing: a Separator splitting each bin into its kits). The recipe is in `docs/guide/recipes.md`.
- The curing-oven kit (`Oven_Module_6m`, its door and window variants, `Oven_Entry`, `Oven_Exit`) has a `Roof` part
  like the paint booth, paint tunnel and dip tank: `hiddenParts` = `["Roof"]` on a station or a placed piece opens the
  oven from above (roof panel, ceiling ducts and lamps, roof ducts, heater boxes and the vestibules' fan units and
  stacks), leaving the walls, columns and gas main. Sizes, sockets, levels of detail and triangle counts are unchanged (the window module: two more).
- A kit piece placed under a station (a dip tank's entry, modules and exit under its element, a decorative booth) can
  hide parts with `simulean_set object=<piece> key=hiddenParts value=["Roof"]`: it was refused as part of the station's
  model, while the station's own `hiddenParts` hides parts of its chosen model only. Setting a station's list now warns
  with the pieces under it that still show a part of those names.
- `simulean_types pack=all` fits in one answer again: a row's `module` is left out when it repeats its `pack` (a
  sector pack's presets). A listing too long for one answer is now cut within the limit — it measured its rows as if
  they stood alone and could pass the limit with a note that cut nothing.
- A team member's view no longer allocates when places ask whether it carries an item.
- A tugger train whose tractor drives back the way it came (a stop at the end of its line, the next one behind it)
  turns its train about: its trailers are no longer drawn folded back inside one another.
- A station's `hiddenParts` given as a JSON list (`simulean_set … value=["Roof","Glazing"]`, the documented form) hides
  those parts: the names were stored with their quotes and matched nothing. A list of texts set through `simulean_set`
  now keeps the texts without their quotes (an expression list keeps them), a hidden part goes with every level of
  detail (`Roof` › `Roof_LOD0/1/2`, or flat `Roof_LOD<n>` meshes), and a name that picks no part is a warning listing
  the model's parts.
- Placed models (decoration and kit pieces) can hide parts too: `simulean_place_model … hiddenParts=Roof,Glazing`, or
  `simulean_set object=<placed object> key=hiddenParts value=["Roof"]` later (a *Hidden Model Parts* component, kept in
  the scene and shown in Play; `instead=` keeps it).
- The item frame is documented (architecture §4.8, `Tools/Blender/README.md`): an item model has its leading end — a car
  body's nose — on its local +Z, the way every item view turns it along its travel; EditMode tests hold the library's
  car body, powertrain, front seat, seat rack and body carriers to it.
- The Play view check (`simulean_capture at= check=true`, `until=`, `simulean_model section=view`) counts a tugger
  train's coupled trailers as carried (each coupled to the one before it, not measured from the tractor), finds a part
  fitted to an item that pokes out of the item's body (not its carrier, nor wheels just below the sills), and over a
  span finds an item leaving before one that came in earlier (a paced line: a warning; a Multi Server's parallel slots:
  information). The view's item rows give each item's heading, look (model, material, tint, variant), carrier and
  fitted parts; `section=layout` in Play says why it is refused and what to ask instead.
- An admission condition that reads how many items an element holds (`element.content`, `content('X')`, `free('X')`,
  `stat('X', …)`…) is checked again whenever that element gains or loses an item: a buffer before a Delay that admits
  `element.content < 11` no longer waits for ever after the first eleven. Likewise an admission reading a list
  (`list('L', 'content')`, `count('L', …)`) is checked again on every push and pull of that list. Models whose
  admissions read no content are unchanged.
- A Delay has an optional *Capacity* (items held at once, in their delay or waiting to leave; 0 = no limit, the default):
  a full Delay refuses items and a freed place takes the next one.
- A Walk Grid bakes from the scene's models, not only its colliders (*Source* = *Colliders And Models*, the default of a
  new grid): the library's station models, placed decoration and building-kit walls carry no colliders, so a grid baked
  from colliders left an oven or a booth walkable. Each object without colliders now blocks the cells under its meshes
  between the floor and the obstacle height (a closed body's inside too; a wall's door gap stays open), with the
  clearance around it; floors, floor zones, markings, doors and the team members block nothing, and each element's work
  place, the transport nodes and a location node inside a closed model stay reachable. Saved grids keep their source:
  set *Colliders And Models* and re-bake (*Bake walkable area*, or the grid's `Bake` action).
- A Grid team gets the same automatic points as a Straight one: each element it serves without a location node is
  reached at the place in front of it where a person works, and a team without a home node starts at its own position —
  a scene whose only team walks on a walk grid no longer needs hand-placed location nodes (before, its members did not
  travel to such an element). Elements with a location node and teams with a home node are unchanged.
- A named port of an element (a Paced Line's station input or call-off port, a Separator's or a Pick Face's empties)
  is `Owner.Port` in every path: study and optimiser metrics (`Final Assembly.Seats.input`), KPI display records and HUD
  pins, `stat('Final Assembly.Seats', 'input')` in expressions and chart axes. A misspelt port lists the element's ports.
- The expression function `param('Element', 'key')` reads a parameter of an element as the run was built — the key a
  study varies, as `simulean_params` lists it — so a model KPI can use the line's takt
  (`param('Final Assembly', 'takt.constantValue')`) instead of a number that goes stale when a study varies it. An unknown
  element or key fails when the model is built, naming the closest key.
- `simulean_params fields=stations[3]` lists one item of a list whole (every field by its path) and
  `fields=stations[3].vehicleSocket` one of its fields; a list's own line still cuts its items short, and the answer says
  how to read one whole.
- `simulean_capture` keeps a fitted framing's camera out of walls and machines: when the framing asked for has its
  camera inside an object or the objects hidden behind a wall, it is taken from higher up or with a wider view instead,
  and the answer's `reframed` says why. A framing that works, a shot, a view and a given `distance` are unchanged.

- The Congestion Heat Map paints the busiest tracks of the moment red by default: for the occupancies the 95th
  percentile of the occupied tracks (at least 5 %) instead of a full track, so a robot grid whose tracks are each busy a
  few % of the time shows its hot spots instead of an all-green network; its legend gives the value at the red end and
  *Scale Max* still fixes it.
- The top bar's progress text sits on the progress bar's centre line, right after the whole bar (its track now visible).
- A Separator in Split mode draws each item's copies stacked on that item, by their order within its split: they no
  longer float higher and higher over the run, and once the item has left, the copies still waiting stand stacked on
  its slot, while the item itself is no longer drawn back onto the Separator when the next one arrives. A process team set on an element that takes none (e.g. a Separator) is now
  warned as ignored when the scene is extracted.
- A Separator holding more than one item in Split mode no longer draws the next item inside the copies still waiting
  from the previous one: the item being split is put back on its slot first and its copies always stack on that slot.
- The paint booth and the car-scale paint tunnel models have their roof as a separate part, `Roof` (the paint booth
  also its window panes, `Glazing`): a station shows the item inside to the camera above with the station model's
  *Hidden Parts* = `Roof`, `Glazing` — before, hiding `Glazing` left the booth closed from above. The dip tank's
  pieces have their hood roof as a child `Roof` too (switch it off to look into the hood).
- Kit models no longer ship sockets with a `.001` suffix: the dip tank exit's `Path_1` / `Path_2` (a Delay's path from
  sockets now uses them), the overhead hanger's `BodySocket`, the turntable's and the oven door / window modules'
  `SkidSocket`, the block workspace's `BlockSocket`.
- The building kit's personnel door opens again: its leaf is `Leaf` (it shipped as `Leaf.001`, which the door view
  did not find) and its leaf meshes sit without the stray 90° turn; the kit is re-baked from its script.

- In Play, a click selects a Storage System from any of its cells (also single-load cells on a transport network's
  nodes) and from a load stored in it — its occupancy, put-aways, retrievals and lanes; a second click (or Shift-click)
  on a stored load, or a click on a load out of its lane (a pod on a robot), shows the load itself: where it is, who
  carries it and its labels.
- With *Names* on, clicking an element's name over the model opens its statistics.
- *Customize ▸ Traffic heat map* switches a scene's Congestion Heat Map and its statistic, shown only when the model has
  traffic on a transport network; its legend joins the HUD's legend.
- The HUD's menus no longer overlap: each row reserves its control's height and a segmented control wraps to the menu's
  width at both densities. The top bar shows the time large with the run state and a progress bar beside it, centred on
  one line, and drops labels on narrow windows before anything overlaps.
- A reaction can change an item's 3D model (*Set Item Model*, view only): **Replace** swaps the item's model, **Add
  Inside** shows a library model inside it — centred, resting on its inner floor, fitted inside or scaled, one more
  piece per firing — e.g. a carton added inside an order tote when it enters the take-away conveyor. The model stays
  with the item, so a visual it gets later shows it too; results are unchanged.
- A *Look By Label* follows its label: when a reaction (or anything else) changes the label it reads, the item's look
  changes at once, not only when the item gets its visual.
- A conveyor (a Length-Limited Lane with a speed) no longer lets items overlap at its entry: it takes the next item
  only once the last one has moved its own length + the gap away from the entry (a stop pauses that), and an item
  offered sooner waits upstream. Results of models whose conveyors receive items closer than that spacing change.
- A load's panel lists its stock by SKU and leaves out the SKUs it does not hold (no more −1 rows); a held SKU at 0
  shows 0.
- The HUD's Teams panel opens a team's statistics (busy, free, requests waiting, utilisation, each member's state) and,
  from its ▸, lists its members, each opening its own.
- The HUD's side lists (stations, queues, teams) hold up to 30 rows and scroll with the mouse wheel, with a thin
  scrollbar; *Customize* scrolls when it is taller than the screen.
- Choose the KPI strip's KPIs in Play: the strip's last tile (or *Customize ▸ Its KPIs*) lists every KPI with its
  value, target and status; switch one on or off and drag to reorder (also the tiles on the strip). The choice is the
  HUD's KPI pins, kept with *Keep in the scene*; *Automatic* goes back to the default.
- The HUD's clock is one tidy chip on one line (time, a small run-state badge, the progress bar and its text), *Views* /
  *Customize* are centred, and the element panel starts below the KPI strip.
- HUD presets set every option they own, so going back to Standard restores it exactly (rows included); each preset
  says what it shows. The heat map's key (T) puts its legend straight into the HUD's legend bar.
- A pod is no longer left standing on a track while its robot drives on: a robot about to pick a load up (or stopped
  as a new step began) no longer draws it on itself while another robot still carries it.
- A pod presented at a goods-to-person bay always shows the operator the face the model presents: one arriving
  showing another face (turned at a station facing elsewhere) is turned to it as it is presented, and several face
  steps in one presentation end at the last one.
- A container a robot carries or holds is always drawn on that robot: no place (a queue, a storage lane, a picking
  station's bins or its returns port) positions it meanwhile.
- KPI display records accept every team statistic a study metric reads — the fleet distances (`team:Fleet.distance`,
  `distance_empty`, `empty_trips`…), preemptions and energy (`team:Fleet.charge_avg`, `charging_avg`, `charges`) — and
  a downtime on several targets by each target's name (`downtime:Name@target.repairs`); a tile of a team that does not
  move or charge shows 0 for those, as a study does.
- **AMR goods-to-person warehouse example** (`Assets/Scenes/Showcases/AMR_Warehouse.unity`): 36 shelf-lifting
  robots on a one-way grid with certified deadlock avoidance carry 120 pods between a pod storage field, six picking
  stations (each holding eight open orders on a put wall and calling its pods ahead) and two replenishment stations fed
  from the inbound docks; batteries with chargers, order totes on a take-away conveyor to packing and the outbound
  docks. Its model card gives the parameters worth varying and the KPIs (lines and orders per hour, station
  utilisation, lines per presentation, fleet by state, charge, forced deadlock resolutions); a Recorder tour of nine
  shots shows it with the runtime HUD and the congestion heat map.
- A new reference model, `amr_warehouse`, mirrors the AMR goods-to-person example (grid, pod storage, picking stations
  with a put wall calling their pods, held robots, replenishment, certified traffic avoidance, batteries); its full
  8-hour shift runs on demand (`referencemodels -- --on-demand`).

- A pod no longer ends up askew after a face turn cut short (it left the bay, changed carrier, or no frame saw the
  turn's end — max speed, a paused run captured at any time): its heading is the turn's target from the moment the
  turn starts; only the drawn rotation eases, as a function of simulation time.
- The view check (`simulean_model section=view`, `simulean_capture check=true`) flags a container standing **askew**
  (not square to a station's operator) and one showing the operator **another face** than the model presents; a
  station's row says which face each presented container shows and which the model presents.
- The **Congestion Heat Map** shows in a capture and a take of a shot that switches it on (`views=`): it is drawn at
  once when switched on, and its legend is composited into the picture (an on-screen legend was in neither).
- **A carried container's heading persists** (a robot's team with `loadKeepsHeading`): a pod keeps the heading it
  stood with when lifted, keeps it as the robot turns under it and where it is set down (no more snapping to a cell's
  or queue's rotation), and turns only at a Picking Station's face-turn step — in place, over that step's time, ending
  with the asked face (1-based, of the station's `faces`) towards the operator. Before, every pick-up turned the pod
  90°–360° from its `face` label, anywhere on the route. The team keys `loadFaceLabel` and `loadTurnSeconds` are
  gone (the face and the turn time come from the station). New storage view option **`laneHeading`** (on in the Pod
  Storage Field preset): a unit stands with its cell's heading until lifted, so a scene gives the pods their starting
  headings by turning the cells.
- `simulean_capture` of a Recorder shot (one, or each tile of `shot=all`) shows the shot's `views=` switches, as the
  take does, and puts them back after the picture.
- The building kit's door list says its spacing: doors snap to the walls' 2 m cells and keep a cell apart, so dock
  doors are 6 m apart at the closest; the refusal of closer doors says so.
- **Traffic: a floor no longer jams behind a robot waiting for a charger.** A vehicle whose task holds it idle (it
  waits, where its last task ended, for a charger a vehicle behind it has claimed) is driven past like a free one, and
  one that has not moved since it stood idle stays so until it moves; before, with `assignment = Batch` such a robot
  could stop a whole fleet with nothing counted. New statistic `traffic.wait_max` (where nodes are reserved): the
  longest a vehicle waited for a track or node, a wait under way included — a study metric and KPI path. Results of
  models with reserved nodes whose vehicles wait idle inside a task change.

- Truck: a remodelled generic cab-over **tractor unit** (modelled lamps, grille, mirrors, steps, air and electric coils,
  fifth wheel; wheelbase 3.70 m — the wheel nodes moved, `FifthWheel` did not), and the curtain-sider **trailer's closed
  side no longer renders black**.
- Picking Station from source containers: **`openOrders`** (default 1, unchanged) holds several orders open at once — a
  put wall of order containers: every line of any open order the presented container holds is picked, the next by
  **`openOrderRule`** (`OldestOrder` or `NearestCompletion`), and each order leaves when its last line is picked; calls
  cover the lines of all open orders. The view stands the open order containers on the station model's bins. The
  **Goods-to-Person Picking Station** preset holds 8 open orders. New result of the station:
  **`lines_per_presentation`**.
- Picking Station: **a call no longer waits for a free place at `callTo`** — `callAhead` alone bounds the containers on
  their way and in the approach cells, the ones beyond the cells waiting on their carriers before the first cell — and
  the waiting orders called ahead are their own key, **`callOrdersAhead`** (default 1; they were `callAhead` orders). A
  station also calls again when a container comes back to its storage. Seeded runs of models with `callAhead` change.
- Warehousing presets set up the goods-to-person loop: the **Pod Storage Field** keeps the robot under a pulled pod and
  gives a call the nearest pod (`transportBy.release = WhenItemLeaves`, `scorePulls`), the **Goods-to-Person Picking
  Station** calls its pods (`callAhead = 4`, wire `callFrom` / `callTo` / `waitingOrders`) and lets the order totes leave
  on a plain link (`transportOrders` off), and a new **Pod Approach Cell** (a one-pod Queue keeping its robot) builds
  the approach. The warehouse recipe walks through the wiring.
- `simulean_capture` of a Recorder shot (one, or `shot=all`) draws no connection overlay by default — the shot as the
  take shows it; `connections=` still asks for one — and every capture's answer says what was drawn (`overlay`).
- `simulean_results action=delete` removes the trace / timeline / comparison CSVs a run wrote (`file=`, `timeline=`,
  `compareTo=`, under `Temp/`), as it does exports and captures.
- A model's or an example's card follows its scene: saved or moved, the card names the scene's new path (`scenePath`).
- `simulean_validate` no longer says a team "has no parking" when its members park while idle (`parkWhenIdle`) on
  parking nodes.
- Recorder: a shot can switch optional views for its own duration — `simulean_record_shot shot=… views='Congestion
  Heat Map'` (or `-Name` to hide one) — and they are put back as they were when the shot ends.
- A goods-to-person picking station's source container, held at the bay by its robot, is drawn on that robot at the
  bay node (turning there for its face) instead of on the station's work socket: the pod and its robot no longer stand
  metres apart at the bay or when the pod leaves.
- Studies, experiments and optimisations are counted before anything is enumerated: over 10,000 scenarios or 100,000
  runs (a search: one iteration's candidates, all its runs) they are refused at once with the count, the factors that
  multiply it most and how to reduce it, instead of filling the memory. Raise the limits on purpose: `maxScenarios` /
  `maxRuns` on `simulean_validate`, `simulean_run_headless`, `simulean_run_start` and `simulean_optimize_start`, a study
  file's `MaxScenarios` / `MaxRuns`, the Experimenter's fields or the SimuLean window ▸ Settings. `simulean_validate`
  answers `scenarios` and `runs`; a large study's check builds a covering subset of its scenarios.
- The transport network's capacities are study factors: `network:network.nodeCapacity` / `segmentCapacity`, a node's
  `network:<node>.capacity`, a track's `network:<From>-<To>.capacity`, `length`, `bidirectional`, `type`.
- A structural key (a name, a reference) given as a factor is refused saying so; `simulean_params` and `simulean_types`
  list such keys apart under `structural`.
- `simulean_vocabulary section=statistics` lists every statistic (traffic `idle_passes`; a team's and a member's fleet
  distances and energy; storage and picking counters; every other name under `more`); `detail=full` answers give each
  element the statistics its type reports of its own, each member its fleet and energy, and the traffic block.
- `simulean_hud` in Play answers `live`: each KPI tile's current value, text, target and status.
- **`trafficDeadlocks = Avoid` now avoids.** A vehicle enters a node only when that closes no cycle and the traffic can
  still be scheduled to rest along the routes it knows (a banker's check, in place of the one-step look-ahead). On a
  network with `nodeCapacity = 1`, one-way aisles (two-way only into dead ends) and every team on Avoid, a deadlock
  forms only after an entry that could not be certified: the new statistic `traffic.uncertified_entries` (a study
  metric and KPI path) counts them, `traffic.deadlocks_resolved` what is still forced. Rings, loop stations with held
  vehicles and dead-end stations fed by a convoy run with neither. Results of models that use Avoid change; Avoid
  without reserved nodes now does nothing; a run with Avoid takes about three times the same run with Resolve.
  `simulean_validate` warns about two-way aisles between junctions. `Resolve` (the default) is unchanged.

- `simulean_models action=copy_example` warns when the copy's scene uses copies of the example folder's assets (new
  GUIDs): such a copy is never written back over the example; `action=open example=… maintain=true` edits the example.
- `simulean_remove` removes instances whose prefab asset no longer exists, by their plain name: `missing=true` (those of
  the names given, or all of the scene's), and several objects at once with `objects='A;B'`. `simulean_validate` warns
  about the scene's missing prefabs (name and GUID) and missing scripts.
- **Goods-to-person presets in the Warehousing pack** (Library and `simulean_add_element type=…`), each an existing
  element with its settings: **Shelf Pods** (a source of 24 pods at the start with their stock labels and face),
  **Pod Storage Field** (single-pod cells on their own nodes, delivered to the cell, nearest-cell scores),
  **Goods-to-Person Picking Station** (source containers, 4 faces), **Pod Replenishment Station** (refills the pods'
  stock), **Mobile Robot Fleet** (AGVs on the network with traffic avoidance, loaded speed, turn time, batteries,
  parking, the pod keeping its heading, battery bars) and **Robot Charger** (the charger model on its dock node). A
  preset can carry its own one-line description (`SimuLeanPresetDescription`); `simulean_add_team kind="mobile robot"`
  gives the AGV look. The agents' warehouse topic has the goods-to-person recipe.
- Recorder: **tracking shots** — `simulean_record_shot shot=Chase follow='Robots 3' object=<stand-in> distance=6
  elevation=30` follows a team member (or `follow=item@Element`, an item through the model) from a steady angle.
- A team's member preview while editing stands where the run starts each member: its own home node, else the team's
  next parking node, instead of every member in one row at the team's home node (36 robots made a 50 m row).
- Building kit: `simulean_place_model action=dress kits=building hall=X,Z origin=x,z doors=west:15.3:dock;…` builds a
  hall of a given size and place with the dock and personnel doors listed, instead of fitting it round the model with a
  door per source and exit. A wall or column of the building standing in an element is now a layout-check problem
  (`simulean_model section=layout`), the same sentence the dressing answers.
- Placeholder boxes: `simulean_place_model asset=Box name=… box=L,W,H colour=…` places a coloured box standing in for
  a 3D model not imported yet; `simulean_place_model asset=<model> instead=<name>` later puts the model in the place of
  every placed object of that name, keeping position, turn, parent and name.
- `simulean_place_model action=check asset=<model>` (or `object=<placed object>`): a 3D model read as text — size
  L × W × H, pivot, triangles and renderers per LOD with the LODGroup's heights, materials and their assigned maps, and
  the named sockets with their offsets — so a model's real size is known before it is placed.
- `simulean_capture at= until=` also answers `frames`: the frame rate of Play over the span as text (frames, average
  and worst frame time, the most members and items drawn, the Game view's size).
- `simulean_models action=open example=<name> maintain=true`: an example's maintainer opens the example scene itself
  and `action=save` saves it in place; without `maintain` an example is still only copied, never opened or saved.
- `simulean_remove` / `simulean_move` / `simulean_rename` also take a placed instance of a project prefab (a
  placeholder, a prefab of the scene's own folder), as they take library models and markers; never its asset, a part
  of the instance or an object of another scene.
- Views of a transport network and its loads (view only; results unchanged):
  - **Network Floor Markings** (Library ▸ Visualization): a code sticker per node, a chevron per one-way track, lanes
    tinted by track type or capacity, filtered by node id and track type; batched meshes, never saved in the scene.
  - **Congestion Heat Map** (Library ▸ Visualization): in a run, the tracks coloured green → red by occupancy, waits,
    time waited or vehicles now, with a legend; off by default, key T.
  - A resource team's **Load Keeps Heading**: the carried load keeps its heading while the vehicle turns under it and
    turns to the quarter turns of its `face` label. Vehicles under traffic control with a `turnTime` now rotate on the
    spot over it instead of snapping.
  - A carried load whose model has a `CarrySocket` rests that point on the vehicle's `LoadSocket` (a shelf pod's frame
    on a robot's turntable) instead of its bottom.
- New 3D models for goods-to-person warehouses (Warehousing): a **Shelf Pod** (a mobile fabric-bin rack a robot drives
  under and lifts, full and sparse fill, with a `CarrySocket`) and a **Robot Charger** (a floor charger with a docking
  point and a status lamp).
- Blender asset pipeline (`Tools/Blender`): `--look` checks a model against its spec file (`specs/<Name>.json`: size,
  sockets, triangle budgets) and renders one contact sheet; `--baked` shows the baked textures of every LOD at 5 m
  and 25 m; `--out DIR` sends a test bake anywhere. Bakes now fill the unused atlas texels and keep the albedo
  colour-only, so far LODs and lower texture quality keep the model's colour.
- `simulean_types type=<one type>`: an answer over ~40 KB (a storage type with `detail=full`) comes a page at a time —
  `page.next` gives the next page's arguments (`offset=`) and the pages together hold every key.
- Storage: **lane scores** — `locationPolicy = Score` with `placementScore`, an expression per candidate lane (the
  highest wins) over the load and the lane: `lane.distance` (from the load's arrival point, along the network),
  `lane['to:NODE']`, `lane.free`, `lane.count`, `top.<label>` (the load at the lane's face); an ABC slotting is such a
  score. `retrievalScore` chooses among the matching loads of a programmatic retrieval (e.g. the one nearest the
  requesting station). **Several I/O points** (`ioNodes[i]`: `node`, `side`; a load's `side` label picks its point).
  **`deliverToLane`**: carriers drive straight to the lane chosen when they set off and collect retrieved loads there —
  a lane of capacity 1 on its own node is a single-load cell (shelf pods on an AMR floor). With the defaults nothing
  changes (every seeded result is the same).
- Picking Station: its **stock and returns ports are carried ends** — they stand at the station's location, so robots
  deliver source containers into the stock port, and the returns go back on the station's `transportBy` (before: a plain
  link). A robot kept under its pod (`transportBy.release = WhenItemLeaves`) stays under it at the bay while it is picked
  and carries it back. New key `transportOrders` (default on): off, the order containers leave by a plain link while the
  team carries only the returns. Models without a transport on the station are unchanged.
- The traffic's statistics are **study metrics and KPI tiles**: `traffic.waits`, `traffic.wait_total`,
  `traffic.deadlocks_resolved`, `traffic.idle_passes` (e.g. a KPI display record `traffic.deadlocks_resolved: target=0
  better=lower`); before they were only in the exports. In the Optimizer's inspector: metric scope *Traffic*.
- A list puller's **`pullsInTransit`** (default 1, unchanged): how many of its pulls may be under way at once (matched,
  the item still on its carrier or being retrieved), so a station fed from a list by carriers is not starved while one pull
  travels. Each one needs a free place.
- Picking Station: **calls the source containers its lines need** — `callAhead` (0 = off, unchanged), `callFrom` (the
  storage's stock list), `callTo` (the first approach cell) and `waitingOrders` (the order queue in front): for the first
  line no container present or called holds, it calls the container holding that SKU that the storage's `retrievalScore`
  ranks best from the approach cell (ties: the other waiting lines it serves), up to `callAhead` on their way or queued.
- Storage **`scorePulls`**: a pull of the published stock takes, among the loads the puller's query matches, the one with
  the best `retrievalScore` from the puller's location (the pod nearest the requesting station); ties keep the list's
  order. Off by default: the list's order chooses, as before.
- Picking Station: **source containers** (`sourceContainers`, goods-to-person). The stock input receives containers —
  shelf pods, source totes — holding several SKUs on their labels `stock_<SKU>`; each order line takes n pieces from a
  container present, turning it first to the line's face (`face_<SKU>`, `faceTurnTime` per step, `faceTurnBaseTime`;
  the container's `face` label follows, for views), then `lineTime`. A container goes back by the returns output once no
  line of the current or the waiting order needs it, so one presentation serves several lines. Off by default: nothing
  changes.
- New results: a storage's `putaways`, `retrievals` and `occupancy` (time-weighted content over its capacity), beside
  its `relocations`; a picking station with source containers: `picks`, `pick_lines`, `source_containers`,
  `face_turns`. All restart at the warm-up.
- **Batteries on any team member** — a team's `energy` group: capacity, initial charge, use per distance (empty / loaded)
  and per hour (idle / busy), charge rate, chargers (one member each). A member under `chargeBelow` after a task drives to
  the nearest free charger (or waits in line) and charges to `chargeTo`; a free member under `opportunityBelow` charges
  while staying available and yields to any request once above `releaseAbove`. Charging is the member state `CHARGING`
  (not utilisation). **`parkWhenIdle`** on a team with parking nodes: a freed member drives to the nearest free one and
  stays available on the way. A team without them runs as before. In a scene: the team's *Park When Idle* and *Use
  Energy* (chargers are transport nodes), and *Show Batteries* — a battery bar over each member and the lamp of a charger
  model lit while a member charges there. New
  results: a member's `charge_avg`, `charge_min` (fractions of the capacity), `charges`, `energy_used`; a team's
  `charge_avg`, `charging_avg` (members charging at once on average) and `charges`.
- Traffic on the network — node reservation, deadlock avoidance, track statistics. With the defaults nothing changes
  (every seeded result is the same).
  - **Node capacity** (the network's `nodeCapacity`, Unity *Node Capacity*; a node's own `capacity`): with 1 or more a
    vehicle holds the node it stands on — idle, parked and working members too — and takes the next track and the node
    at its end together. Idle vehicles standing on a route are driven past and counted (`traffic.idle_passes`).
  - **A track's own capacity** (`capacity` on a track; 0 = the network's segment capacity).
  - **`trafficDeadlocks = Avoid`** on a team (default `Resolve`): a vehicle looks ahead and waits before the entry that
    would close a deadlock. It keeps a one-way grid with spurs and loop stations free of forced resolutions at a
    moderate number of vehicles; what it cannot avoid is still resolved and counted (`traffic.deadlocks_resolved`).
  - **`speedLoaded`** (the speed with something on board; network, matrix, straight and grid travel) and **`turnTime`**
    (time per 90° of heading change at a node, under traffic control) on a team.
  - A **`segments`** table in the results (and the *Segments* sheet): each track's traversals, waits, time waited and
    mean occupancy.
  - Traffic costs about a third less time per run than before (a route's tracks are resolved once).
- **Fleet allocation:** a team's `assignment` says who chooses — `TaskFirst` (default, unchanged), `ResourceFirst` (each
  freed member takes the best request; the new request field `distance` is measured from it, so `requestOrder =
  |distance` is the nearest task first) or `Batch` (free members and waiting single-member requests matched at once with
  the least total distance, by the engine's own Hungarian solver; `batchPeriod` collects requests between matchings). A
  new choice-rule site, `IAssignmentRule` (`assignmentRule`, `simulean_rule_new kind=assignment`), scores each request ×
  member pair instead. New results for the members of a moving team and the team's sums: `distance`, `distance_loaded`,
  `distance_empty`, `empty_trips`.
- **A carrier that stays with its load:** `transportBy.release = WhenItemLeaves` (Unity: *Release* in the Transport
  block; default `AtDelivery`, unchanged). A carrier that delivers to an element which carries its items on with the same
  team stays under the load, HELD and unavailable, while the item is there — queue cells, a station working on it — and
  carries it on itself: one request and one task per visit instead of one per leg, no empty trip in between. With node
  reservation it stands on the node of the place its load is in and moves with it. Released when the item reaches an
  element that does not carry it on with that team, or leaves by another way. The time under the loads is the members'
  `state:HELD`; `ResourceDispatcher.Holds` tells which member holds which item, for views.
- A Storage System's `transportBy.release = WhenItemLeaves` (Unity: *Release* now shown on a storage's Transport
  block) keeps the carrier of a retrieval pulled from its published stock under the load in a pulling element that
  carries it on with the same team, as a direct transport does: a pod's visit storage → queue cells → station → storage
  is one request. Default `AtDelivery`: nothing changes.
- A member kept under its load in a place (`transportBy.release = WhenItemLeaves`) is drawn under that load at the queue
  cell or station — the load standing where the place draws it — instead of the load jumping onto the member at the node; the
  member's view key `heldLift` (`Lowered` default, or `Raised`: the load kept on the lifted table).
- Fixed: an empty container a Separator sent on through its next elements was drawn back on the separator's slot (two
  containers on one queue cell); empty containers waiting at a full empties port now stand past the separator's slots.
- Fixed: the mouse wheel zoomed a hundred-and-twentieth of a step per notch in Windows players (the camera divided an
  already scaled reading by 120). A pen or a touch screen now points, selects and pans as the mouse does.
- Recorder takes show the **runtime HUD** (Presentation by default): KPI tiles, legend, the shot's title band, the clock
  and the SimuLean icon, composited on the GPU and refreshed on the video's own clock. Per shot (`simulean_record_shot`
  `hud`, `kpis`, `charts`, `focus`): a preset or none, the KPIs shown first, trend charts, the elements the shot is
  about; a name that does not resolve refuses the take. Optional **end card** (`endCardSeconds`): the wordmark, a
  title and the headline KPIs.
- HUD **model kinds** (Auto, Basic, Manufacturing, Logistics, Service): the panels are laid out for the model and the
  likely bottleneck is marked only where it means something (switchable). Clicking an operator, a vehicle or a crane
  shows its stats in the drawer. New agent command **`simulean_hud`**: preset, kind, panels, pins, KPI display records,
  theme — and what the HUD will show, with the names it cannot resolve.
- HUD **state dots** over the stations (or every element), the selection, the likely bottleneck and the element of the
  row under the mouse ringed in the view; element labels and Recorder captions gain `{kpi:…}`, `{metric:…}`,
  `{state}`, `{util}`, `{content}`, `{output}`, `{wip}` from the HUD's last capture.
- HUD **Data** tab: the model's data tables with their origin, size, when they were read and which elements read them —
  with a check that each finds the columns it needs —, a preview of each as the run read it, *Export as read*, *Open
  origin*, one result table at a time with its own export, and the run's results exported to CSV, JSON or Excel.
- HUD **charts strip**: the scene's dashboard charts as cards along the bottom, paged when they do not fit (the
  dashboard's old window, its corner and columns settings are gone). *Customize ▸ Keep in the scene* keeps the HUD
  settings changed in Play.
- HUD: **teams** (members by state, utilisation, requests waiting) and **downtime** (stops in progress, the machines
  stopped longest) panels; the **selection drawer** — click an element to see its KPIs, charts and detail on the right,
  pin it or frame it — replaces the old inspector window (scenes keep their settings and contributors); the *Analyst*
  preset; the icon instead of the wordmark on narrow screens.
- HUD **Run settings** (click the clock): a speed slider, the run length in calendar time or in s / min / h / d, the
  warm-up; and a **headless run** from the HUD — the model runs to the end without the 3D view, the panels show its
  results, *Export (Excel)*, *Back to live*.
- **New runtime HUD** (UI Toolkit, replaces the old one in every scene with no change needed): a top bar with the
  SimuLean logo, run state, clock, run and speed controls, seed, views and help; KPI tiles with target status and
  trend; the stations ranked by how much they constrain the flow with the likely bottleneck marked and explained;
  queues fullest first; the state legend. *Customize* switches the preset (Standard, Minimal), dark / light theme,
  density and each panel. It scales with the screen and shows in player builds.
- **KPI display records** (the clock's *KPI Display*, config `KpiDisplay`): label, unit, format, target, warning
  threshold, which way is better, trend and where a KPI shows (`oee: label=OEE format=P1 target=0.85 warn=0.75`); a
  record may name any metric path (`Exit.output`, `team:Ops.utilization`). Checked when the model is built.
- Time series now include the model's KPIs (`kpi:name`), so a KPI can be charted over time.
- The engine computes the live interface's view model (`LiveSummary`): KPI tiles with status and trend, stations ranked
  by how much they constrain the flow with the likely bottleneck marked, queues fullest first, teams, stops in progress;
  and its design tokens (`UiTokens`: dark and light themes from the SimuLean brand, state colours, spacing, type).
- New car body: a generic late-1970s compact hatchback with modelled lamps, bumpers and a pressed hatch, period steel
  wheels; its bare-metal and primer states show no lamps or bumpers (not fitted yet). The dip tank's bath reads as
  liquid and the bodies dive fully under it; the car-carrier truck has a coloured cab.
- People move more naturally: standing people shift their weight, look round and sway, each at their own pace; the
  walk has its bob and hip turn; operators at a car on a line lean in and reach (a new `Assemble` clip).
- Paced line view: a vehicle entering while the line moves rides in with it instead of appearing on the one leaving,
  and a vehicle coming down from a raised section keeps its hanger until it is down.
- The pipeline renders soft shadows (4096, 220 m); a concrete floor takes a tint (`SimuLeanFloor.concreteTint`).
- **Showcase Look** tool: post-processing, anti-aliasing, ambient occlusion, ambient light, reflections and an outside
  ground for demos and videos (captures and recordings too); a scene without it is unchanged.
- **Item carriers:** an element can mount what its items ride on (a skid, a skillet, a hanger) — it travels with the
  item until another element changes it. View only.
- Scenes with a building or crane kit are much smaller: the kit's generated pieces are rebuilt when the scene opens
  instead of being saved in it.
- `simulean_move rotY=` turns an element, team, tool or decoration (in place, or as it moves).
- New 3D models for car plants and line supply: dip tank, curing oven and high-bay body store kits; skillet, overhead
  hanger with its rail and a lift assist; line-side flow racks, a kit cart, high-bay lamps and cable trays; a car-carrier
  truck; a roll-frame trailer for the tugger train; an oven module with inspection windows and a lit inside.
- Paced-line view sections (a carrier and a height from a position on: skillets, raised hangers) and a resequencing
  bank shown on a store's compartments (`slotsRoot`).
- Agent commands: an object field takes a library model by name, `simulean_apply` moves turn (`rotY`) and refuse unknown
  keys, `place_model along=z` rows, hanging lamps are not reported as floating, an element's footprint leaves out the
  decoration under it, a recording can start at a model time; the visibility check sees through open racks and frames
  (rays tested on the meshes), a resequencing bank's items in its store's slots are not reported outside it, and
  removing decoration names the shots and fields that pointed at it; the views' check knows hung items, a store's upper
  compartments and a line's operators at their posts.
- A concrete floor surface (`SimuLeanFloor.surface`), floor zones painted as a line with a hanging sign, and vehicles
  that turn smoothly through the corners of a paced line's path.
- **Item look variants:** Set Item Look's value names a material of the item's model (`'Primer'`, or `item.colour` by a
  label), listed in the new **Item Materials** tool — a car body in white, primed and painted without prefabs per state.
- **KPIs on screen:** the runtime HUD shows the model's KPIs live (top right); a KPI named `_x` stays a hidden helper.
- A Delay can give the items that enter a look (**Item Look**): an order becomes the part it stands for.
- Paced-line operators walk to their own station (beside its pitch), not all to one point of the line.
- Member homes and parking nodes now work for straight-travel teams too (they were ignored).
- Agent commands: `simulean_place_model asset=Marker` places an empty named point (a line's path waypoint, an item
  position); move / remove / rename take placed library models and markers, and `Name#2` picks one of several of a name;
  the dressed hall can leave out its roof beams (`roofBeams=false`); a capture with `connections=none` is clean (no marker
  discs); a floor zone is rebuilt when set; the view check reads a queue's / delay's grid area.
- Agent commands: setting a station's look (`custom`, `selected`, `modelYaw`, `hiddenParts`) rebuilds its model at once
  and adds the station model to an element without one; **`hiddenParts`** hides parts of a model (kept when rebuilt); an
  object field can name a part of the element's own model (`inItemPosition = ExitSocket`); a model placed under a
  scaled parent keeps its own size.
- **Model KPIs**: the clock's *Model KPIs* (`kpis`) define the model's own indicators as `name = expression` over the
  run's statistics and the KPIs before them (an OEE: availability, performance, quality); reported as
  `model.kpi:name` and read by the dashboard, studies and exports.
- **Resequencing Bank** (Manufacturing): parallel lanes that restore a planned sequence and keep colour blocks together
  — a selectivity bank; `released_in_sequence`, `out_of_sequence`, `sequence_adherence`, `group_runs`, `group_run_avg`.
- Paced line stations can **work** on each vehicle with **operators** of a team (`workTime`, `operators`, `crew`; a
  work-only station switches off *Fits Parts*): the line waits for the work — `work_stops`, `work_stop_time`.
- 95th percentiles: a Queue's `stay_p95`, a Sink's `tis_p95` and every item statistic's `p95`
  (`Element.tally:name:p95`). A storage system reports its `relocations` (blockers re-homed to reach a load).
- The warm-up now restarts the traffic counters (`waits`, `wait_total`, `deadlocks_resolved`) and the counters of the
  storage system, pick face, base-stock replenisher, call-off point and a paced line's call-off orders; they included
  the warm-up period (a traffic wait under way at the warm-up counts from it). Results of
  models with a warm-up and one of these change accordingly.
- Fleets spread out: a team member can have its own home node (`members[i].homeNode`), and a network team shares
  parking nodes (`parkingNodes`) — members start on them and, with *Return Home*, go after each task to the nearest
  free one. `simulean_validate` warns when vehicles under traffic control start stacked on one node, and
  `simulean_model` shows the members' homes and the parking nodes.
- Faster large networks and conveyors: routes come from one shortest-path search per origin (the same routes), traffic
  no longer builds text keys per step, a conveyor's exit and view read one lane at a time, and a vehicle measures its
  load once. A 20 × 12 grid with 20–80 vehicles runs 1.7–3.3× faster.
- A team's member order can name one of its named orders (*Resource Order Name*, `resourceOrder`), so a study compares
  member orders — nearest (`|distance`) against longest idle — as it does request orders.
- An inter-arrival Source brings several items per arrival (`itemsPerArrival`, default 1): a blocked source holds the
  batch, a lost arrival loses it whole. One `simulean_apply` can change a rack's layout and set its lanes; the types of
  a preset give the fields of the type it places; `simulean_card append=true` adds to a field's text;
  `simulean_results action=read compareTo=` compares a set after the run; a full answer gives each element the KPIs of
  its type (no utilisation for a sink or a queue). A result set saved in the project database keeps the model's
  warnings of each run.
- `simulean_capture at=` checks the moment against the clock of the active scene; with another scene open it could take
  that scene's clock, accept a time past the run's end and enter Play. `simulean_test_status` answers `aborted` when
  Unity's Test Runner stops mid-run (it stayed `running`).
- Clearer answers: metrics joined by `,` say to separate them with `;` (they failed as an unknown statistic); a factor on
  a reaction that only changes the items' look says identical results are expected (not "the factor may not bind"); the
  Queue capacity note says 100 is the default value, needing nothing when set on purpose; `simulean_diagnose` types a
  queue `Queue`, as the other commands; `simulean_apply` gives an added team's member names.
- A Multi-Server now draws an item waiting for its operator (or its setup) in its slot at the station; it stayed where
  it came from — at the buffer or the source — until the operator arrived.
- Checking what the run's views show without reading pictures: `simulean_model section=view` (in Play, also paused)
  answers per element the items it holds against those drawn, where they stand and how high they pile, per team each
  member's place, way and load, and the problems — items not drawn, outside their station, floating or inside each
  other, a pile far above its station, a member off its way or inside a machine, a load away from its carrier;
  `simulean_capture at=<model time or date>` enters Play, drives the run to that moment and renders the picture there
  (or with `check=true` answers that check), and with `until=` / `every=` checks the views over a span and says when
  each problem was first seen — a job read with `simulean_capture wait=50`, stopped with `cancel=true`.
- Presenting a model takes fewer retries: a camera view keeps the objects it frames, so `simulean_view` given only new
  angles frames them again (it turned about a pivot fitted for the old angle); `simulean_capture view=<name>` takes the
  picture from a camera view, `objects=` with `shot=` / `view=` checks those objects from that framing and
  `objects=all` checks every element; the `at=` answer names the model's time unit, and the framed line counts each
  team's members. `simulean_record_shot`: with `replace=true` a record naming an existing shot keeps its other fields;
  a non-zero `orbit=` with an object makes an orbit shot; listing with no Recorder answers an empty list; every answer gives the
  output format (and `simulean_record_start` warns before Play when it writes only frames) and an edit says whether the
  captions' placeholders resolve. The speed check measures a glide out to an overview against the overview (a glide in still
  against its own framing) and its warnings give the seconds needed. `auto=tour` follows the material flow — feeders shown where they feed, returns and
  empties with the area nearest them, each area captioned by its main element or role, no tiny target shot alone.
  `simulean_run_headless metrics=output:Sink` answers the form meant (`Sink_output=Sink.output`). A shot frames
  several objects (`objects='A;B'`, or `objects=all` for the whole model; looking at their middle, the distance fitted to all of them); `fit=true` lengthens
  every glide and orbit that is too fast in one call; reframing the view the reset view stands at moves the reset view
  with it.

- Dressing a scene in one call: `simulean_place_model action=dress` fits the floor to the model, builds an industrial
  hall round it with the building kit (doors at the sources and exits, `height=`), stands an overhead crane's runway on
  columns when nothing carries it, marks the areas and the walkway, and places the library packs' decoration by role (a
  supply pallet per manual station of a manufacturing scene, aisle rails along a rack, waiting seats behind a queue of
  patients — each pack's decoration only for the elements of its sector); `kits=`, `margin=`, `objects=`,
  `preview=true`, `clear=true`. What it makes is tagged as generated: dressing again keeps what is as planned and
  follows a re-layout, clearing never touches objects placed by hand. The layout check also reports decorations
  standing in each other and crane runways with no column under them.
- The *Building ▸ Workshop* preset's crane now runs on the hall's column brackets only (it also stood on columns of its
  own, two columns at each bracket); the hall is built by the same builder as a dressed scene's, with the same layout.
- Presenting a model without reading pictures: `simulean_view` sets the scene camera's views (keys 1–9, the reset
  view) framed like a capture; `simulean_capture` is 960 × 540 by default, takes `size=thumb|small|full`, makes one
  contact sheet of every shot (`shot=all`) and answers a framing's problems as text without rendering (`check=true`:
  a target out of the frame or hidden, a camera under the floor or inside an object); `simulean_record_shot` takes a
  whole shot list in one call (`shots=[…]`, `replace=true`), writes an automatic tour (`auto=tour`) and checks every
  shot (also speed and caption placeholders); `simulean_record_start` refuses a take with a blocking shot problem
  unless `force=true`. Agents read these in the on-demand topic `docs/agents/topics/present.md`.
- Recording a video is cheaper: the frames are read back from the GPU without stalling it, captions are burnt in place,
  the Recorder's anti-aliasing is a setting (`antiAliasing`, default 4), and each take reports its milliseconds per
  frame (`timing.csv`, `simulean_record_status`).
- The layout as text: `simulean_model section=layout` answers a summary and the layout's problems — overlapping
  footprints (turned with their objects), floating objects, objects off the floor or outside the building, flow running
  against +X, a flow line crossing an element, decoration inside an element, gaps narrower than an aisle (`aisle=`) —
  and, when asked (`fields=`, `objects=`, `detail=full`), where each object stands (place, turn, footprint, 3D model,
  stage along the flow). `simulean_validate` and `simulean_move` report overlaps of turned footprints the same way.
- The layout by parameters: `simulean_move action=arrange` lays out the model from its flow in one undoable call
  (stages along +X, branches in rows, aisles between footprints, teams in front of the stations they serve, lists
  behind; `style=line|u|grid`, `origin`, `objects`, `keep`, `rotate`, `preview=true`) and answers each move and the
  problems left; `simulean_move`, `simulean_apply`'s `move` and `simulean_place_model` place an object beside another
  (`near= side= gap= align=`, in that object's own frame, an aisle of 1 m by default), and `simulean_place_model
  count= step=` places a row of copies in one call.

- The test gate runs on Windows, macOS and Linux (Windows PowerShell or PowerShell 7) and CI runs the standalone suites
  on the three systems; [CONTRIBUTING.md](CONTRIBUTING.md) explains how to propose a change.
- A capture without a graphics device (a batch run with `-nographics`) refuses with a clear message.
- `simulean_run_headless`, `simulean_run_start` and `simulean_optimize_start` write the runs' state timeline
  (`timeline=<csv>`: every element's and resource's states over time) and job trace (`file=<csv>`: every item's stay in
  each element) to files; the answer gives the files and their row counts.
- Expressions get `worktime(a, b)`: an element's working time between two instants, from its shifts — a replay holds
  a job or anchors its end in calendar time while the shift pauses the work.
- A history comparison matches a job done at another parallel station (`Weld 2` for `Weld 1`) and counts it in
  `same_station`, counts the jobs that went through in no time (`untimed`) and no longer gives a crew to a station
  without a team; `utilization_onshift` is a metric of every element (its utilisation when it has no shift).
- `simulean_models action=neutral` opens the neutral scene; `simulean_load_table` on a missing object says how to add a
  data table of its own.
- `simulean_run_headless` / `simulean_run_start` take `compare=<csv>`: each scenario's run is compared with a recorded
  history (start / end errors, same station, crew overlap, order, progress), the per-job table written to a file.
- A shift takes dated extra windows (`extraWindows`: `2026-11-14 06:00-14:00` for a Saturday, `22:00-24:00` for
  overtime) on top of its weekly pattern, also on a holiday.
- The agent guide has a topic for replaying a recorded history through a model and forecasting from now
  ([docs/agents/topics/history.md](docs/agents/topics/history.md)): the data to prepare and the factors that force each
  job's end, earliest start, station and crew.
- A station's job can name its crew: `processBy.crew` (Resources ▸ Process *Crew*) is an expression giving the names of
  the members who do the job, separated by `;` (from a label or a data table). The job then takes exactly those members,
  however many the requirements ask; empty keeps the requirements.
- A study can turn a distribution into a formula: its type `Expression` and the formula are factors
  (`Station.setup.time.strategyType = Expression`, `Station.setup.time.expression = …`). A setup without a crew whose time
  is `max(0, <date> - now())` holds a job until that date. The catalog lists an Expression distribution's formula as text.
- SimuLean is archived on Zenodo with each release: [doi:10.5281/zenodo.24460337](https://doi.org/10.5281/zenodo.24460337)
  (all versions).

</details>

## 1.3.0 — 2026-11-20

The agent interface after evaluation rounds with AI agents building models from written briefs, and a cleaner code base.

**Agent interface**
- Compact answers with pages for long studies; vocabulary sections in `simulean_vocabulary`; field tooltips in
  `simulean_types` / `simulean_params` on request; the model's own warnings in run and study answers.
- New commands and operations: `simulean_move` (and the `move` operation of `simulean_apply`), `simulean_results
  action=delete` for what the commands wrote; `simulean_set value=""` clears a field.
- Studies: paired scenario comparison (`compareTo`), min / max over replications, derived metrics that read the
  factors, a downtime's enabled switch and declared text settings as study factors; an incomplete scenario's error
  gives the model's values; `simulean_validate` takes horizon, replications and seed.
- `simulean_model` names the teams, shows a timetable's rows, every downtime in the logic, and each team's and
  downtime's metric paths; `simulean_capture` frames the model with its nodes and teams and draws the connections.
- Clearer errors and notes: errors name the team path or the Multi-Server, notes on metrics, factor levels and full
  buffers at a deadlock, circular waits, default capacities, distributions echoed as set.

**Engine**
- Sources: a rate per period (non-stationary Poisson arrivals from a rate table).
- Statistics: a Sink's time in system (`tis_*`), a Queue's `stay_p90`, user properties as metrics (`property:NAME`),
  `downtime_total` (time stopped) next to `downtime_scheduled`.
- Downtime: an *After Current* stop waits for the work in hand instead of cutting it; a new downtime takes its kind's
  state and mode (a shift: `OFF_SHIFT`, *After Current*).
- Resources: requirement-only resource uses; a use's team is its switch and its default team.
- Fixes: carriers waiting at a puller deliver once each when it resumes; a downtime's pooled repair wait is weighted by
  the crews that arrived; logic priorities, skipped outputs and the BLOCKED reason reported right.

**Unity**
- Team placement and overlaps, the crane team's edit-mode preview as in the run, every resource use drawn in captures.

**Project**
- Opening the project needs no git: the unused *MCP for Unity* package (a git dependency) was removed; every
  package comes from Unity's registry.
- Prebuilt runners for Windows, macOS (Apple silicon) and Linux attached to the release: the editor downloads the one of
  its machine on first use, so studies run outside the editor without installing .NET (SimuLean window ▸ Settings ▸
  *Download the runner*).
- A clean first open: physics settings upgraded, the deprecated VS Code package removed, no serialization warnings.
- The Universal Render Pipeline (URP 17.6) replaces the deprecated built-in one: every material converted to URP Lit,
  the model importer makes URP materials, the connection overlay draws after each camera.
- The Input System package replaces the deprecated Input Manager for the camera, HUD and run-time panels.
- The hall crane's runways stand on steel columns of the building kit, kept clear of every work station and its floor zone.
- The shipyard example: a hall of two bays with a bridge crane each (the sub-assembly and the turning bay), the
  goliath crane parked clear of the level-luffing crane.

**Code and tests**
- The engine's model build in named passes, namespace cycles removed, duplicated helpers merged; the Unity commands edit
  through one edit session; extraction rules testable without the editor.
- The standalone test suites on GitHub Actions (Windows, .NET 10); a lint for comments that should say why, not when.
- Documentation for agents as a core guide plus topic modules (resources, warehouse, logic, setup and data); the paper
  linked in the README and `CITATION.cff`.

## 1.2.0 — 2026-11-09 (milestone, in 1.3.0)

Resources, setups and operating logic.

**Resources**
- Preemption on everything that uses resources (modes None, Resume, Restart, Abort); a resource's breakdown hands its
  work over.
- Repair crews: a downtime repaired by members of a team (`WAITING_FOR_REPAIR`); a team as a downtime's target.
- Resources from several teams, all at once or in order; reserving room downstream before a job; securing the process
  resources before the part enters (Multi-Server).
- Max-wait timers on resource requests, queue items and list pulls (Give Up, Reroute, the *Wait Timed Out* signal).
- Team `state:X` shares in results, series and study metrics; stop a run when there is no progress.

**Setups**
- Setup / changeover times on the Multi-Server, the Combiner and the Picking Station; a setup matrix; grouping by setup.

**Operating logic**
- Typed settings for every element (one settings class per type), the parameter catalog built from them.
- Best-score routing, a Queue's offer order, expressions in list queries and orders, a team's named request orders,
  the admission wake-up and the *Retry* action, the Token Pool preset, the *Set Item Look* action.
- The logic viewer (*Tools ▸ SimuLean ▸ Model Logic*, `simulean_model section=logic`) and choice rules written in C#
  (`simulean_rule_*`), with rule warnings in `simulean_validate`.
- One expression language everywhere: contexts, `origin.` / `destination.`, `stat` / `team` / `list` / `count`,
  `has(x)` and `??`, `ln`, `exp`, `clamp`, `triangular`, `lognormal`; expressions checked as they are entered and at
  build (unknown names, NaN, text arithmetic).
- A stopped source holds, pauses or loses its arrivals.

**Examples**
- `Workshop_Resources`, `Setup_Changeover`, `Workshop_Advanced`, `ChoiceLogicDemo`; a model card and a result check for
  every example. `CombinerScene` and the old resource example scenes were removed.

**Breaking changes**
- Catalog and config keys are the settings' field paths (e.g. `processBy.priority`, `tasks[i].duration`); item labels
  are `name = expression` records. Scenes made with an earlier version are migrated when the project is updated; keys in your own
  scripts or study files must be renamed.
- Public names in US spelling (states `TRAVELING`, …) and clearer names: `offerOrder` / `offerScan`, `gated`,
  `arrivalsOnStop`, `jobOnMemberStop`.
- Exchange format 2 (typed settings): a model or study file written by an earlier version must be exported again.

## 1.1.0 — 2026-11-04 (milestone, in 1.3.0)

Studies outside the editor, the Warehousing pack and the model frame.

**Studies outside the editor**
- The runner `simulean` (`Tools/Runner`, .NET 10): studies and optimisations from the editor run in a separate process
  with identical results, about 10–25× faster on long runs; self-contained builds for Windows, macOS and Linux.
- The model as JSON without Unity (exact round trip), the study as data, whole result sets as JSON.

**Warehousing and line supply**
- A storage's stock as a model list, named ports and element metrics; pick faces and a base-stock replenisher; milk
  runs (tugger trains, rail shuttles); call-off points, a paced line and a sequencing station; procedural racks, floor
  markings and signs; the `Warehouse_ToLine` example.
- The Separator (the Combiner's inverse; a Line-Side Unpacker in the Manufacturing pack) and the Combiner's assembly
  view: components travel onto the main item, packing on load, Palletizer and Tote Packer presets.
- Storage with physical dimensions, put-away by a transport team, pass-through after a minimum dwell time.

**Modelling environment**
- Modelling in the Scene view (Place tool, the SimuLean bar), a 100 × 100 m floor in new scenes, a click on an
  element's part selects the element.
- The model frame: every element view flows along +X and faces −Z; scenes and prefabs migrated.
- Model management: a models folder, model cards, the Models tab, `simulean_models` / `simulean_card`.
- Library entries folded in families with rendered icons; new 3D models (AS/RS stacker crane, turning rollers,
  inspection reject pusher, unpacking and picking stations, hospital furniture); resource teams visible by default.
- Fixes: a queue is BLOCKED while none of its items can leave, a conveying speed for
  length-limited lanes, a team option to return home after each task, downtime totals during a running stop.

**Breaking changes**
- The Unpacker is replaced by the Separator; the Gate Queue is the Queue's *Release on command*.
- Every random use of an element draws from its own stream: seeded results differ from 1.0.

## 1.0.0 — 2026-10-22

First public release.
