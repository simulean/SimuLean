# Content packs — distributing sector art and example scenes as downloads

Steps 1 to 4 (the resolver, the classification, the move and the core-only run) are implemented; the archives and the
download are designed only. It covers how the sector **content** of SimuLean (3D models, their
textures and materials, the item and member prefabs that show them, and the example scenes) leaves the public
repository's tree and ships as one downloadable archive per pack, while the **code** of every pack (element types,
presets, views, the engine's sector libraries) stays in the core. New code modules (a continuous-flow library, for
instance) are a separate concern: optional assemblies found by discovery, designed elsewhere.

Read first: [`architecture.md`](architecture.md) §4.6.1 (the Library window and its packs), §4.8 (the 3D asset
library, the model postprocessor and the decoration rules) and §3.15 (the regression net).

## 1. Why

The repository is mostly art. Measured on the development tree (`git ls-tree`, decimal MB):

| Part of the tracked tree | Size | Share |
|---|---|---|
| `Assets/SimuLean.Unity/Art/Models/` (FBX + baked PNG sets + materials) | ~565 MB | ~81 % |
| `Assets/Scenes/` (`Showcases/` ~46 MB, `Packs/` ~48 MB, `Tutorials/` < 1 MB) | ~94 MB | ~14 % |
| everything else (engine, Unity layer, tools, docs, tests) | ~37 MB | ~5 % |
| **total** | **~696 MB** | |

Two scenes carried most of the scene weight: the first shipyard example (~44 MB, since replaced by a 2 MB one) and
`Showcases/Fulfilment_Centre.unity` (~28 MB). The largest model folders are sector ones (`CarBody` ~45 MB, `SPMT`
~20 MB, `ShipyardPeople` ~18 MB, `HospitalPeople` ~16 MB, the container set `Container20/40/40HC` ~29 MB).

The public repository squashes each release into one commit, so its history keeps every blob that any release
shipped. Its tree grew from ~280 MB (models ~244 MB) at 1.0.0 to ~390 MB (~302 MB) at 1.3.0 and ~540 MB (~452 MB) at
1.4.0; a fresh clone's `.git` is already ~487 MB. Each release that adds or re-bakes a sector's models adds its full
size to every future clone, for every user, whether or not they model that sector. The sector **code** is small
(roughly two thousand lines of presets and views; the engine's sector libraries are a few files): it is the art and the
scenes that do not scale.

Constraints that shape the design (all verified on the tree):

- **No Git LFS** (`.gitattributes` has only line-ending rules). Adding LFS to the public repository would not shrink
  its existing history and would add a quota for every clone; this design avoids needing it.
- **Two assembly definitions only**: `SimuLean.Net` (the engine) and `SimuLean.UserLogic`. The whole Unity layer,
  every pack's code included, compiles into `Assembly-CSharp` / `Assembly-CSharp-Editor`. Content packs therefore
  carry **no code**: a pack's code ships with the core, so a missing pack never breaks compilation.
- **Packs only filter the Library window today** (`SimuLeanPacks` in `Core/SimuLeanLibraryAttributes.cs`:
  Core, Manufacturing, Intralogistics, Automotive, Healthcare, Shipbuilding, Ports; `shownPacks` in
  `ProjectSettings/SimuLeanSettings.json`). Hiding a pack hides its tiles; the types still build and run.
- **Paths to the model library are hard-coded.** 46 C# files name `Art/Models` literally and 62 also reach it through
  `LibraryPresets.Models` / `SimuLeanModelPostprocessor.ModelsRoot` / `ModularKit.ModelsRoot` (~135 references in
  all), core files included (`Editor/UnityStackerEditor.cs` loads `GantryStacker/GantryStacker.fbx`; element attributes
  name icons such as `Art/Models/AssemblyLineKit/SlatConveyor_6m.fbx`). Most uses are editor code or attribute
  metadata; at run time models reach the scene through serialized references (prefabs, scene objects), never paths.
  One resolver already exists: `SimuLeanCommands.ModelAsset(model)` (a folder → its `<Folder>.fbx` or only model;
  `Folder/File`; an `Assets/…` path), used by the commands, `SceneDress` and the Ports presets.
- **The postprocessor and the decoration rules assume one root.** `SimuLeanModelPostprocessor` handles the folders of
  `Assets/SimuLean.Unity/Art/Models/` that hold their own `<Folder>_Albedo.png`; `SceneDress.FolderPacks()` attributes
  each folder to a pack by which pack's Library entries use it most.
- **One export.** `Tools/Release/export_public.py` writes the committed tree minus `public-exclude.txt` into the public
  repository; `release.ps1` builds the runner archives that the GitHub release carries. There is already one download from a release in the editor:
  `RunnerRelease.Url` / `ExternalRunner`.
- **Regression net.** The reference models and their baselines (`StandaloneTests/referencemodels/`) are built in code
  by the engine (headless): they need no art and no scene, sector ones included (`container_terminal`,
  `fulfilment_centre`, `automotive_plant`, the erection models). Of the 145 EditMode test files, ~20 name a sector and
  ~21 load library models or member / item prefabs; two open a sector scene (`ExampleResultTests`,
  `BlockTurnViewTests`).

## 2. Decisions

1. **The core ships Core, Manufacturing and Intralogistics content**; **Automotive, Shipbuilding, Ports, Healthcare and Airport**
   are content packs, and a **Showcases** pack carries the heavy example scenes. Manufacturing stays in the core because
   the general stations (CNC, assembly bench, paint booth, palletizer…), the people (`Operator`), the vehicles (`AGV`,
   `Forklift`, `PalletTruck`), the building and crane kits and the load units are what the Core and Manufacturing
   elements, the tutorials and the default decoration show. Intralogistics stays because its models are small (~41 MB
   before the texture diet), shown by default in new projects, and shared with the core's storage elements: keeping it
   avoids a download for the most common first model. Its showcase scene, like every scene over a few MB, goes to the
   Showcases pack, which depends only on the core and on the packs of the sectors it shows (the one exception to rule 3,
   for scenes only: the Library offers both downloads together).
2. **A pack is content only**: models, materials, textures, the prefabs that show them (members, item looks), its
   example scenes and their data files (unless they go to the Showcases pack). Its code (presets, views, `[SimuLeanDecor]` rules, element types, engine
   libraries) stays in the core, unchanged in place. So the Library can always list a pack's entries and say what is
   missing, and a model built with a pack's elements still extracts, builds, runs and optimises headless without it.
3. **Every model folder belongs to exactly one pack, and a pack depends only on the core.** A folder used by two
   packs, or by a pack and the core, is core content. (A pack-to-pack dependency would mean ordered downloads and
   partial failures; hoisting the few shared folders costs a few MB in the core.)
4. **One layout for packs in every project:** `Assets/SimuLean.Packs/<Pack>/` with `Art/Models/<Folder>/`,
   `Prefabs/`, `Scenes/` and a `pack.json` manifest. In the development repository the packs live there, in the tree,
   as they do today under other folders: authors work exactly as now. Only the public export splits them out. The
   development repository stays one repository with every pack (no pack repositories, submodules or LFS).
5. **Archive format: `.unitypackage` first** (§6 weighs it against UPM), one per pack per release, attached to the
   GitHub release beside the runner archives and installed from the Library window.
6. **A missing model is never an error.** Everything that looks up a library model goes through one resolver; an
   absent model gives a placeholder and one warning naming the pack to download, never an exception or a failed
   placement (§3).
7. **Moves keep GUIDs.** Folders are moved with their `.meta` files (Unity's `AssetDatabase.MoveAsset`, or `git mv` of
   asset and meta together), so every scene, prefab and material keeps its references, in this repository and in users'
   projects once the pack is installed.

## 3. The library-model resolver

A static service `LibraryModels` (`SimuLean.Unity/Core/LibraryModels.cs`, in the runtime assembly so that runtime
components' editor-only loaders such as `ModularKit.Load` use it; its asset lookups are editor-only) replaces every
hard-coded path and absorbs `SimuLeanCommands.ModelAsset`, `LibraryPresets.Models` and the two
`ModelsRoot` constants. `LibraryModelsWatcher` drops its folder index when the asset database changes under a root.

- **Model ids, not paths.** Code names a model as the commands already do: `Folder` (its own model: `<Folder>.fbx`,
  else `.prefab`, else its only model) or `Folder/File` (a kit piece, a variant, a controller). Attribute strings
  (`Icon`, `Model`, `[SimuLeanPresetIcon]`, `[SimuLeanDecor(asset)]`) take ids; a full `Assets/…` path stays accepted
  for user models outside the library.
- **Roots.** `Assets/SimuLean.Unity/Art/Models/` (core) and every `Assets/SimuLean.Packs/*/Art/Models/` (and, if UPM
  is adopted later, `Packages/com.simulean.pack.*/Art/Models/`). The resolver keeps an index *folder → (root, pack)*,
  rebuilt when the asset database changes (`LibraryModelsWatcher` marks it stale). A folder name found under two roots
  is a configuration error (`DuplicateFolders()`; a test fails, below).
- **Which pack owns a missing folder.** The core keeps a small generated table `PackContents.json`
  (`Assets/SimuLean.Unity/Core/`, read by `PackContents`: folder → pack; each pack's scenes and prefabs are added with
  the move), written by the classification tool (§4) from the development tree. With it, a lookup of an absent folder knows *which* pack would provide it and the
  Library knows what each pack contains without the pack installed.
- **API.**
  - `string Path(string id)` — the asset path, or null when absent.
  - `GameObject Load(string id)` — the model, or null; no log.
  - `T Load<T>(string id)` — any asset at an id (a controller, a material), or null.
  - `GameObject LoadOrWarn(string id, string context)` — the model, else null and **one warning per id per editor
    session**: *"Library model 'CarBody' (context) is in the Automotive pack, which is not installed (SimuLean window ▸
    Library ▸ Automotive)."* Never throws. Callers keep their own fallback (a preset places its element without the
    model, as it did when a model was missing); a placed stand-in box comes with the placement question of step 6.
  - `string FolderPath(string folder)`, `string FolderOf(string pathOrId)`, `string IdOf(string path)`,
    `bool IsLibraryPath(string path)`, `IReadOnlyList<string> Roots()` — for code that searches or classifies the
    library (the postprocessor, the model listing, the dress rules).
  - `string PackOf(string id)` — the pack that owns a folder, installed or not (replaces the root-path half of
    `SceneDress.FolderPacks`, whose usage-based attribution then only checks the table).
  - `bool IsInstalled(string pack)`.
- **Callers.** Presets and composites (`LibraryPresets`, `AutomotivePresets`, `HealthcarePresets`, `NavalPresets`,
  `PortsPresets`, `IntralogisticsPresets`, `FulfilmentPresets`), the custom editors (`UnityStackerEditor`,
  `UnityStorageRackEditor`, `ModularKitEditors`), the pipeline (`SceneDress`, `LayoutCheck`, `ModelCheck`,
  `SimuLeanCommands`), the tools (`LibraryIconRenderer`, `PeopleAnimationBuilder`, `HandMadeModelFrame`,
  `SimuLeanModelPostprocessor`), `ModularKit`'s editor-only piece loader and the tests. Runtime components keep using
  serialized references; their tooltips and doc comments name ids instead of paths.
- **Postprocessor.** `SimuLeanModelPostprocessor.IsLibraryFolder(path)` asks the resolver's roots instead of one
  prefix; the material, LOD and readable-kit rules are unchanged. Its once-per-Library heal pass covers every root. On a
  read-only root (UPM) it never writes: the `.mat` files are shipped with the pack (they are committed today).
- **Commands.** `simulean_place_model` without a model lists installed models and, separately, the packs not
  installed with their folder count; placing an absent one answers a `warnings` entry and places the placeholder.
  `simulean_validate` reports a scene's references to models of packs that are not installed (a scene opened with a
  pack missing shows Unity's missing-mesh / missing-prefab state; the report says which pack restores it).
- **Decoration.** A `[SimuLeanDecor]` rule whose model is absent is skipped with one note in the dress answer (the
  scene is dressed with what is installed).

**Tests** (EditMode, all in the core):

- `LibraryModelsTests.MissingModelWarnsOnce` — `LoadOrWarn("NoSuchFolder/NoSuchPiece", …)` returns null, logs
  exactly one warning (a second call logs none), never throws; `Load` returns null without a log.
- `LibraryModelsTests.AbsentPackFolderNamesItsPack` — with a temporary `PackContents` entry for a folder that is not on
  disk, the warning names that pack.
- `LibraryModelsTests.ResolvesFolderKitPieceAndAssetPath` — the three id forms resolve as `ModelAsset` did
  (the existing `HealthcarePresetsTests` cases move here).
- `LibraryModelsTests.FolderNamesAreUniqueAcrossRoots`.
- `PackContentTests.EveryFolderHasOnePack` and `PackContentTests.PacksDependOnlyOnCore` — over the GUID graph of the
  tree: no file of the core (scenes, prefabs, materials, controllers) references an asset of a pack, and no pack
  references another pack's assets. This is the rule that keeps a missing pack harmless.
- `LibraryModelsTests.NoLibraryPathOutsideTheResolver`: no `Art/Models/` text in a `.cs` file outside `LibraryModels`
  (code, comments and tooltips name ids).

## 4. Layout

```
Assets/SimuLean.Unity/Art/Models/        core content: Core, Manufacturing and Intralogistics folders
Assets/SimuLean.Packs/
  Automotive/   pack.json  Art/Models/<Folder>/…  Prefabs/…  Scenes/ (its small scenes)
  Shipbuilding/ …          Prefabs/Items/Shipbuilding/…, ResourceMembers/Fitter…
  Ports/        …
  Healthcare/   …          Prefabs/Items/Patient, ResourceMembers/Doctor, Nurse, BedPorter…
  Showcases/    pack.json  Scenes/Fulfilment_Centre.unity, Shipyard_Block_Workshop.unity, Automotive_Plant.unity,
                           Container_Terminal.unity, the healthcare showcases… (+ their folders and data)
  Education/    pack.json  Practicals/<Name>/Statement.md, Scenes/ (start models), Solutions/<Name>/ (document and models)
Assets/Scenes/                           stays in the core
```

`pack.json`: `{ "name": "Healthcare", "version": "1.5.0", "core": ">=1.5.0 <1.6.0", "folders": […], "scenes": […],
"sha256": "…" }` (the hash is the archive's, written by the release). The core refuses to import a pack whose `core`
range excludes it (a clear message, not a broken import). Pack versions follow the core's release version: one
release, one set of archives.

**Classification** is computed, not hand-listed: the pack tool (`Tools/Packs/classify.py`, or a developer menu in the
editor) starts from each folder's Library usage (`SceneDress.FolderPacks`'s rule), adds the scenes' and prefabs' GUID
references, and promotes to core any folder used by the core, by Manufacturing, or by two packs. Its output is the
proposed move and `PackContents.json`; a developer reviews it once. A first reading of the tree suggests, for
example, `CarBody`, `MarriageStation`, `FramingStation`, `DipTank`, `CuringOven`, `PaintTunnel`, `SkidConveyor`,
`BodyStore`, `JisSeats`, `AssemblyCarriers`, `CarCarrier` in Automotive; `StsCrane`, `StackingCrane`, `ContainerShip`,
`ContainerAgv`, `Container20/40/40HC`, `ContainerChassis*`, `QuayKit`, `TruckGate` in Ports; `SPMT`, `ShipBlock`,
`ShipItems`, `ShipyardPeople`, `BlockWorkspace`, `GoliathCrane`, `WeldingGantry`, `LevelLuffingCrane` in Shipbuilding;
`HospitalPeople`, `HospitalBed`, `Stretcher`, `Wheelchair`, `ReceptionDesk`, `ConsultationBox`, `WaitingChairs`,
`HospitalDoor`, `HospitalWall` in Healthcare; `ShelfPod`, `ToteShuttleAsrs`, `PutWall`, `G2PStation`,
`CrossBeltSorter`, `DecantStation`, `CartonErector`, `PackingBench*` in Intralogistics — and keeps in the core what the
core or Manufacturing also uses (`WarehouseLoadUnits` for the supply-pallet rule and the item looks, `TuggerTrain`,
`TruckTrailer`, `RailShuttle` if a core preset uses them). The tool's answer, not this list, is authoritative.

A first estimate from the direct GUID references of the scenes and prefabs (a folder used by two sectors' scenes, or
by a tutorial, counted as core; models plus the pack's scenes):

| Content | Models | Scenes | Total |
|---|---|---|---|
| Automotive | ~154 MB | ~4 MB | **~158 MB** |
| Shipbuilding | ~87 MB | ~44 MB | **~131 MB** |
| Ports | ~79 MB | ~9 MB | **~88 MB** |
| Intralogistics | ~41 MB | ~32 MB | **~73 MB** |
| Healthcare | ~35 MB | ~4 MB | **~39 MB** |
| **Core** (Core + Manufacturing models, tutorials, everything else) | ~170 MB | < 1 MB | **~207 MB** of ~696 MB |

These figures predate the texture diet (the library's PNG maps went from 403 to 285 MB, losslessly) and put
Intralogistics in a pack; with Intralogistics's models in the core and the heavy scenes in Showcases the split is measured by
the classification and written below.

**Measured split (the classification's answer on the development tree after the texture diet).** Sizes are
the files on disk (models with their textures, materials and meta files; scenes with their folders); the core is the
whole of `Assets/` minus the packs:

| Content | Size | What |
|---|---|---|
| **Core** (Core, Manufacturing, Intralogistics, tutorials, code) | **~235 MB** | 56 model folders, the people and vehicles every sector uses, the folders two sectors share (`SPMT`, `GoliathCrane`) |
| Automotive | ~105 MB | 11 folders (`CarBody`, the paint-shop and final-assembly kits, `CarCarrier`…) |
| Showcases | ~91 MB | `Fulfilment_Centre`, `Container_Terminal`, `Automotive_Plant`, `AMR_Warehouse`, `Shipyard_Block_Workshop` |
| Ports | ~57 MB | 10 folders (containers, quay and yard cranes, `ContainerShip`, `TruckGate`…) |
| Shipbuilding | ~43 MB | 6 folders (blocks, workspace, cranes, `ShipyardPeople`) and its item and member prefabs |
| Healthcare | ~29 MB | 8 folders (`HospitalPeople`, beds, stretchers, rooms…), the porters, `Patient`, `Walk_In_Clinic` |

The tool settles these through its rules: a folder only one sector's code or scenes use is that sector's; registries
that name every sector (`PeopleLooks.asset`, `LibraryPresets`' member kinds, the icon and animation tools) decide
nothing (`softReferences` in `Tools/Packs/pack-overrides.json`, which also seeds folders that nothing names yet). Run
`python Tools/Packs/classify.py --why <Folder>` to see who uses a folder.

Two refinements the tool must settle: the Ports presets use Shipbuilding and Intralogistics models as stand-ins (Goliath
crane, SPMT, robot charger), which rule 3 would hoist to the core (~32 MB); and a few folders are referenced only from
code (presets, `[SimuLeanDecor]`) or not at all yet (`RailShuttle`), which the GUID scan cannot see.

## 5. Release: core plus one archive per pack

**As built.** The export routes the packs instead of excluding them: `export_public.py` prepares and checks every
pack file like any other and writes `Assets/SimuLean.Packs/` to a second folder (`--packs`), so the gate still scans
them. `Tools/Packs/build_unitypackage.py` builds the archives from that tree and the table of their sizes and hashes;
the table is a release constant of the core (`Core/PackArchives.json`, set by `release.ps1` like the engine
fingerprint and checked again against the archives built from the final export) rather than a field of
`PackContents.json`, and it is attached to the release as `SimuLean-packs-<version>.json`. With `-UnityTests` the
second run installs the archives with the editor's own installer. The plan was:

`release.ps1` gains a pack step after the export:

1. **Export** as today, with `Assets/SimuLean.Packs/` added to `public-exclude.txt`: the public repository's tree is the
   core. The public-export check (`export_public.py --gate`) also runs over the pack trees — they are published too, in
   the archives — so deny terms and leaks are caught the same way.
2. **Build the archives** `SimuLean-<Pack>-<version>.unitypackage`, one per pack, from the committed pack folders. A
   `.unitypackage` is a gzipped tar of one directory per asset GUID (`asset`, `asset.meta`, `pathname`), so
   `Tools/Packs/build_unitypackage.py` writes it without an editor, deterministically (sorted entries, fixed mtimes),
   and records its SHA-256 in that release's `pack.json` copy and in the core's `PackContents.json` (so a download is
   verified against the hash the core shipped with).
3. **Fresh-import test** (`-UnityTests`): the export opened in batch mode **without packs** runs the EditMode suite
   (pack-dependent tests are ignored, §7); then the same copy **imports every archive** and runs the suite again. The
   second run proves the archives import cleanly into a core-only project and that GUIDs resolved. (Each run ~45 min
   today; the core-only run gets faster as the import shrinks.)
4. **Release notes** list each archive with its size; `gh release create` (the GitHub CLI, signed in once by the
   author) attaches the runner archives and the pack archives, so no archive is uploaded by hand. A GitHub release asset may be up to 2 GB; the largest pack today is ~160 MB (Automotive, before
compression).

## 6. `.unitypackage` vs UPM

| | `.unitypackage` (imported into `Assets/SimuLean.Packs/<Pack>/`) | UPM package (`com.simulean.pack.<pack>`, tarball or git URL) |
|---|---|---|
| Install | `AssetDatabase.ImportPackage(path, false)` from the Library button; or double-click | Package Manager *Add from tarball / git URL*, or the button writing `manifest.json` |
| Editing / saving scenes | Normal assets: scenes open and save; users adapt the examples in place | Read-only: scenes must be shipped as `Samples~` and copied into `Assets` to be edited |
| Our postprocessor | Works unchanged (writable folders) | Must never write (materials shipped); the heal pass must skip immutable roots |
| Versioning, removal | `pack.json` + our compatibility check; remove by deleting the folder | Native versions, dependencies on a core version, clean removal |
| Updates | Re-import overwrites changed files; a renamed file leaves the old one behind (the tool deletes files the new `pack.json` no longer lists) | Native |
| Build in the release | Python, no editor, deterministic | `npm pack`-like tarball of a `package.json` tree; a git URL would need one repository (or LFS) per pack |
| Core is a package? | Not needed | Packs could depend on it only if the core became a UPM package too (a larger change; today it is a project) |
| Development tree | Identical layout to the users' (`Assets/SimuLean.Packs/`) | Embedded packages under `Packages/` in this repository, a different layout from what users get when installed from a tarball |

**Recommendation: `.unitypackage` now.** It matches how SimuLean is used (a cloned project whose example scenes users
open, change and save), keeps the postprocessor and the development layout unchanged, and builds without an editor.
UPM becomes attractive if the core itself is ever distributed as a package (registry, semantic dependencies); the
resolver's roots and `pack.json` are designed so that a UPM root can be added then without changing callers.

## 7. The editor: "not installed → download"

**As built.** The states are *installed (version)*, *not installed (size)* and *update available* (one release, one
set of archives, so there is no *incompatible*; an installed pack is current while its content is the one the core's
table lists, whatever release it came from, so an untouched pack is not downloaded again); they are in the Library's
*Pack content* fold with *Install* / *Update* / *Remove* and *Install from file…*. A click on a greyed preset offers the
install only, and the *GameObject ▸ SimuLean* menu has the same offer in place of the pack's presets — there is no placement with placeholder models and no first-run offer: nothing is proposed that the user
did not ask for. The installer does not use `AssetDatabase.ImportPackage`: it verifies the archive against the core's
table, unpacks it with its own reader (which refuses paths outside the pack's folder, links and code files) and replaces
the pack's folder, so what was validated is what is written and an update leaves no old file. The plan was:

- **Library tab.** The row of pack switches shows each pack's state: *installed (version)*, *not installed (size)*,
  *update available*, *incompatible*. A shown pack that is not installed still lists its entries (from code, as today);
  their tiles are drawn greyed with the pack's badge, and placing one asks first: *"The Healthcare pack (~40 MB) is not
  installed. Download and import it now, or place it with placeholder models?"* A pack's block has a **Download**
  button. *Models ▸ Examples* lists the pack's example scenes as *in pack X, not installed*.
- **Download.** `PackInstaller` (editor, beside `ExternalRunner`) downloads
  `https://github.com/simulean/SimuLean/releases/download/v<core version>/SimuLean-<Pack>-<version>.unitypackage` with
  a progress bar and cancel, checks the SHA-256 from `PackContents.json`, then imports it non-interactively and
  refreshes the resolver's index and the Library. A failed download or a hash mismatch leaves nothing behind and says
  why; an offline user gets the URL to download by hand and *Import from file…*. Nothing is downloaded without the
  user's click (no background downloads, no telemetry).
- **Agents.** A command `simulean_packs` (list / install) and a new `installed` field beside the `pack` that
  `simulean_types` already gives let an agent see what is missing; installing stays an explicit command (it downloads). It needs a
  concept in `Optimization/Vocabulary.cs` and the command reference regenerated.
- **New projects.** `DefaultShown` keeps Manufacturing and Intralogistics shown; on first open of a core-only project the
  SimuLean window offers, once, *"Download the Intralogistics pack (~… MB)?"* (dismissable; remembered in
  `SimuLeanSettings.json`).

## 8. The gate, public CI and baselines

- **Standalone suites and reference baselines: unchanged.** They are engine-only and use no art or scene; sector
  reference models stay in the core with the sector code they test. Public CI (`standalone-tests.yml`) runs them as
  today.
- **Development gate: unchanged in coverage.** The development tree has every pack, so the pre-commit EditMode run is
  the full suite, as now.
- **Tests that need a pack** carry `[RequiresPack(SimuLeanPacks.Healthcare)]`, which ignores the test with a reason
  when the pack is not installed (`Assert.Ignore`). Candidates: the two scene tests (`ExampleResultTests`,
  `BlockTurnViewTests`), the preset tests that check what a preset places (`HealthcarePresetsTests`,
  `PortsPresetsTests`, `AutomotivePresetsTests`, `IntralogisticsPresetsTests` — split so that the code-level checks
  (pack, section, description, values from the reference model) still run without art), and model-specific view tests
  (node names, rigs). The core-only fresh import (§5) is the check that no test silently needs a pack; a pack-free
  test that touches a pack asset fails there.
- **Conformance and parameter catalog** are code-level (element kinds, keys, metrics) and do not change.
- **The public-export check** scans the pack trees too; the architecture lint gains the no-path rule (§3).

## 9. The public repository's history

Moving the packs out stops the growth from sector art; it does not shrink the existing history (~487 MB). Options:

1. **Keep the history** (recommended). From the first core-only release, each release adds only core deltas. A note
   in the README and the getting-started guide recommends a partial clone (`git clone --filter=blob:none`) or the
   release's source zip for users who do not need history. The pack archives on releases are not part of any clone.
2. **Rewrite the public history** (drop pack paths from every past commit with `git filter-repo`). It shrinks clones
   but changes every commit and tag id: existing clones and forks break, tags cited from the Zenodo records no longer
   match the repository (the archived zips stay valid). Only worth it if the history passes ~1 GB.
3. **A new public repository** for the core from that release on, the old one archived. Clean, but splits stars,
   issues, links and the concept DOI's story; not recommended.

To keep the core from growing by accident: the release prints the size of the blobs the new public commit adds
(compared with the previous public `main`) and warns above a threshold (e.g. 25 MB). Re-baking a core model's
textures is the usual cause; bake only what changed.

## 10. Steps

Each step is a separate change that ends with the full gate green.

**Step 1 — The resolver.** `LibraryModels` with the API of §3 and its tests; every caller moved to ids; the
`ModelAsset`, `LibraryPresets.Models` and `ModelsRoot` constants removed; the lint rule.
*Done when:* no `.cs` outside the resolver contains `Art/Models/`; the resolver tests and the full EditMode suite pass;
the Library, presets and dress place exactly what they placed before (compare one scene of each pack).

**Step 2 — Classification and `PackContents.json`.** The classify tool, its reviewed output, the dependency tests
(`PacksDependOnlyOnCore`, `EveryFolderHasOnePack`). Folders shared with the core move to the core list (no files move
yet: the test runs on the planned assignment).
*Done when:* the tests pass on the planned assignment; the size of the core content and of each pack is written in
this document.

**Step 3 — The move (done).** As built: the files moved with `git mv` (asset and `.meta`, so the GUIDs are the same);
member and item prefabs are named by a prefab id (`Prefabs/ResourceMembers/X.prefab`, `Prefabs/Items/X.prefab`) that
`LibraryModels` resolves in the core and then in each pack; the fixture scenes of tests that need a pack lie in
`Showcases/Scenes/Tests/` (the development tree only: no table lists them, and the export and the archive builder refuse
them); the reference models read their own copy of the healthcare showcases' tables
(`Assets/SimuLean.Net/Testing/Tables/`), so the engine's tests need no pack; `pack.json` has the name and the contents
(version, core range and hash come with Step 5). The plan was: in the editor, one pack at a time, `AssetDatabase.MoveAsset` of its folders, prefabs and scenes
to `Assets/SimuLean.Packs/<Pack>/`; the postprocessor's roots; `pack.json`. Paths that documents cite are updated
(architecture §4.8, the guides, the agent docs).
*Done when:* every scene and prefab opens with no missing reference; the GUID set before and after the move is
identical; the full gate passes; `git log --follow` shows renames, not new files.

**Step 4 — `[RequiresPack]` and the core-only run (done).** As built: the tests are marked per method rather than split
(`[RequiresPack]`, or `RequiresPackAttribute.NeedPackOf(id)` per case), and `Tools/Packs/core-only-run.ps1` is the
run: 1120 tests passed, none failed, 142 ignored, each for a missing pack. The plan was: the attribute, the split preset tests, a core-only batch run
(the export without `Assets/SimuLean.Packs/`).
*Done when:* the core-only EditMode run has no failure and its ignored tests are exactly those marked.

**Step 5 — Archives in the release (done).** As built: §5. A dry run gives the core export and one archive per pack
(six: the four sectors, Continuous and Showcases), identical bytes when built twice. The plan was: `build_unitypackage.py`, the release step, the two fresh-import runs, notes and
`gh release` lines; `public-exclude.txt`; the release procedure.
*Done when:* a dry run produces the core export and five archives; importing all five into the core-only copy passes
the full EditMode suite; the archives are byte-identical when built twice.

**Step 6 — Download in the editor (done, the download itself unverified).** As built: §7. Installing from the folder
of a dry run's archives into the core-only copy (`core-only-run.ps1 -InstallFrom`) goes through the installer's whole
path with a local source; the download from a GitHub release is exercised only once a release carries archives. The
plan was: `PackInstaller`, the Library states and button, the placement question, the
first-run offer, `simulean_packs`, the user guide and the agent docs; `CHANGELOG.md` under *Unreleased* (a
**Breaking change**: example scenes and sector models now come from the release's packs).
*Done when:* in a fresh core-only clone, Download installs a pack from a test release, its example scene runs, and
removing the folder returns the Library to *not installed* without errors.

## 11. Risks

- **Hidden core-to-pack references** (a core prefab or material pointing at a pack's texture, a scene of the tutorials
  using a sector model). Mitigation: the GUID-graph test of Step 2 before any file moves, and the core-only run.
- **User projects made with an earlier version** reference sector models by GUID in their own scenes. After updating
  the core, those meshes show as missing until the user downloads the pack — then they resolve, since GUIDs never
  change. The upgrade note says so; `simulean_validate` names the pack.
- **Unity re-imports on move** (the postprocessor's material and LOD rules re-run for ~2,500 files): do the move in
  one editor session per pack, check that no `.mat` or `.meta` changes beyond the path.
- **Pack/core version skew** (a pack built for another core): `pack.json`'s `core` range and the release's single
  version keep them in step; the installer refuses an incompatible pack with a message.
- **Download reliability** (proxies, offline classrooms): manual download + *Import from file…* is always offered.
- **The release gets slower** (two fresh imports). Mitigation: the core-only import is smaller; the all-packs run can
  be skipped on a patch release that changes no pack (the archives are then copied from the previous release with
  their hashes, checked to be identical).
- **Discoverability**: a new user no longer finds the showcases in the clone. The README and the window's Models tab
  list them with their download, and the first-run offer brings the default pack.
- **The development repository keeps growing** (its object store is ~955 MB): this design does not change it; LFS or a
  separate art repository for development are independent decisions.
