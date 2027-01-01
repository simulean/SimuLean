# `simulean` — SimuLean studies out of the editor

The engine (`Assets/SimuLean.Net`, compiled from source), the headless factory and the study runner as a command-line
program: no Unity. Architecture: §3.5 (`ConfigJson`, `StudySpec`, `EngineFingerprint`).

```
dotnet build Tools/Runner/simulean.csproj -c Release
dotnet Tools/Runner/bin/Release/net10.0/simulean.dll version
dotnet Tools/Runner/bin/Release/net10.0/simulean.dll run study.json --out results.json
```

| Command | Answer (JSON on the standard output, or `--out FILE`) |
|---|---|
| `version` | `{"format", "kind": "version", "engine", "runtime"}` |
| `run FILE [--out RESULTS] [--threads N] [--quiet]` | `{"format", "kind": "results", "engine", "settings", "scenarios", "errors", "warnings", "seconds"}` — the answer of the editor's `simulean_run_headless` (`StudySpec.Answer`); progress `runs d/t` on the standard error |
| `validate FILE` | `{"format", "kind": "validation", "engine", "ok", "elements", "scenarios", "metrics", "errors", "warnings"}` |

**Batch** — a batch file (`{"kind": "batch"}`, `StudyBatch`: the editor's studies with their scenarios applied) given to
`run` answers the whole result set: `{"format", "kind": "resultset", "engine", "resultSet", "errors", "warnings", "seconds"}`
(`ResultSetJson`).

`--stream` (what the editor uses): each run on its own line as soon as it ends (`{"kind": "run", "index", "run"}`), the
set without its runs last; runs are compact (`ResultSetJson`: statistic names once per run, numbers as base64 doubles).

**Session** (`simulean serve`, what the editor uses): answers `{"kind": "ready", "engine", …}`, then reads one JSON line
per request on its standard input — a batch envelope with an `id` (answered as with `--stream`, the `id` on every line),
`{"kind": "cancel", "id"}` (the runs done come back), `{"kind": "release"}` (ends the planners' programs kept ready: their
licence is free for the editor), `{"kind": "exit"}` (or the end of the input). Batches run one
after another; a failed one answers `{"kind": "error", "id", "message"}` and the session goes on.

A session also keeps **one model loaded** and runs it with the values it is given, which is what [`Tools/Python`](../Python/README.md)
uses (`ModelSession`). Every request has an `id`, which comes back on every line of its answer:

| Request | Answer |
|---|---|
| `{"kind": "load", "file"}` | `loaded`: `elements`, `horizon`, `warmup`, `timeUnit`, `writtenBy` (the engine that wrote the file, its root key `engine`), `madeWith` (its SimuLean, the root key `simulean`) |
| `{"kind": "describe"}` | `description`: `parameters` (`path`, `label`, `kind`, `value`, `min`, `max`, `options`, `length`) and `metrics` (`path`, `value`, of one run) |
| `{"kind": "evaluate", "points": [{path: value}…], "metrics": {name: path}, "replications", "seed", "threads", "horizon", "warmup", "confidence"}` | `evaluation` for each run as it ends (`point`, `replication`, `seed`, `values`, `end`, or `error`; `t` = the Student quantile of the interval), then `evaluated` |
| `{"kind": "save", "file", "names", …}`, the rest as `evaluate` | `saved`: the points run again with every statistic, written as the Results tab opens them |

A point that cannot be run answers its `error` and the others go on; a path or a metric the model does not have refuses the
request. `simulean serve --parent PID` ends when that program does, also in the middle of a run.

**Input** — a study file `{"format": 2, "kind": "study", "model": {…}, "study": {…}}` (`StudySpec.Serialize`: the model as
`ConfigJson` writes it, the study's fields as `simulean_run_headless` takes them: `Horizon` (−1 = the model's), `Replications`, `Seed`,
`Factors`, `Metrics`, `Scenarios`, `Where`, `Derived`, `Confidence`, `Warmup`, `NoProgress`, `Detail`, `Threads`, `CompareTo`), or a model file alone
(one run with the model's settings). A `format` newer than the runner's is refused.

**Files of another version** — every file also says at its root the SimuLean that wrote it (`"simulean": "1.6.0"`) and its random
generator (`"random"`). A file of a newer version, or of one that drew its random numbers in another way, runs with a warning in
the answer that its figures may differ. A setting that a later version took away is still understood for a year, with a warning
(`OldNames` in the engine). What cannot be read is refused by its name, and the message says which version wrote the file and
what to do. A file without these keys is read without a word about them. Every answer has `simulean`, the runner's own version.

**Engine fingerprint** — `engine` in every answer: a hash of the engine sources the runner was built from
(`Fingerprint.targets` at build time, `EngineFingerprint.OfSources` in the engine; `runnertests` checks they agree). The
editor compares it with its own and never uses a runner built from other sources. The self-contained builds under
`dist/` (git-ignored) are not rebuilt by anything but `publish.ps1`: `runnertests` warns when this machine's one was
built from another engine (rebuild it with `powershell -File Tools/Runner/publish.ps1`, or delete it), and the release
(`Tools/Release/release.ps1`) builds its own from the exported engine and refuses one whose engine differs.

**Size** — a study file or a batch past its limits (`MaxScenarios` / `MaxRuns`, 10 000 / 100 000 by default) is refused
(exit code 2) before anything is enumerated.

**Errors** — `{"format", "kind": "error", "engine", "message"}`; exit code 2 for bad input (command, file, format,
study), 1 for any other failure. What the engine logs while it runs goes to the standard error and into the answer.

Models that need Unity's physics (a team moved by physics without a travel calibration) cannot run here: they run only
in the scene, and the extraction's message says how to calibrate the travel. **Self-contained builds**: `powershell -File Tools/Runner/publish.ps1` (with `-Version <x.y.z>` it also writes the release's archives `dist/SimuLeanRunner-<x.y.z>-<rid>.zip`, which the editor downloads when its engine is the release's — `RunnerRelease`) → `Tools/Runner/dist/<rid>/simulean[.exe]`
(win-x64, osx-arm64, linux-x64; the .NET 10 runtime bundled, one compressed file of ≈ 37–40 MB, start ≈ 0.1 s; not
trimmed nor AOT, as the codec and the engine build by reflection; ready-to-run, so less is compiled at start). The runner
uses the server garbage collector (`simulean.csproj`): a run allocates ≈ 140 MB and the workstation collector made
parallel runs stop each other.
