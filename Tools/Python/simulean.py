"""Evaluate a SimuLean model from Python: give it values, read what comes out.

    import simulean

    with simulean.load("plant.json") as model:
        r = model.run({"Lathe.capacity": 2}, metrics={"made": "Exit.input"}, replications=10)
        print(r["made"].mean, r["made"].half_width)

        # many at once, in parallel
        rs = model.run_many([{"Lathe.capacity": n} for n in range(1, 9)], metrics={"made": "Exit.input"}, replications=10)
        best = max(rs, key=lambda r: r["made"].mean)
        model.save("study.json", rs)         # opens in the editor: SimuLean window > Results > Open...

``plant.json`` is written by the editor: SimuLean window > Experiments > Export for Python. The simulation runs in the
runner, a program apart that keeps the model loaded, so neither Unity nor any Python package is needed.

``model.parameters()`` and ``model.metrics()`` list what can be set and what can be read, with their paths.
"""

import collections
import hashlib
import json
import math
import os
import queue
import re
import shutil
import subprocess
import sys
import threading
import time
import warnings

__all__ = ["load", "Model", "Result", "Results", "Metric", "SimuLeanError", "RunnerNotFound", "RequestRefused", "RunFailed"]
__version__ = "0.1.0"


class SimuLeanError(Exception):
    """Any error of this module."""


class RunnerNotFound(SimuLeanError):
    """The runner, the program that simulates, was not found."""


class RequestRefused(SimuLeanError, ValueError):
    """Nothing was run: a path the model does not have, a metric it does not report, a model file that cannot be read."""


class RunFailed(SimuLeanError):
    """The point asked for could not be run, or not within its time; ``result`` says what is known of it."""

    def __init__(self, message, result):
        super().__init__(message)
        self.result = result

    def __reduce__(self):
        return RunFailed, (self.args[0], self.result)


class _RunnerEnded(SimuLeanError):
    pass


class Metric:
    """One metric of one point: ``values`` has a number per replication, in the order of ``Result.seeds``.

    ``mean`` is of every replication. When one has no value (it failed, or what is measured never happened in it) the mean
    is nan, since the mean of the others would make a point look better than it is; ``n`` counts those that have one."""

    def __init__(self, values, t):
        self.values = values
        self._t = t

    @property
    def n(self):
        return sum(1 for v in self.values if not math.isnan(v))

    @property
    def mean(self):
        return math.fsum(self.values) / len(self.values) if all(map(math.isfinite, self.values)) else math.nan

    @property
    def std(self):
        """The standard deviation between replications (nan with one)."""
        m, n = self.mean, len(self.values)
        return math.sqrt(math.fsum((v - m) ** 2 for v in self.values) / (n - 1)) if n > 1 else math.nan

    @property
    def sem(self):
        """The standard error of the mean."""
        return self.std / math.sqrt(len(self.values))

    @property
    def half_width(self):
        """Half the width of the confidence interval of the mean."""
        return self._t * self.sem

    def __repr__(self):
        return "%.6g" % self.mean + ("" if math.isnan(self.half_width) else " ± %.3g" % self.half_width)


class Result:
    """What a point gave: ``result["made"]`` is a :class:`Metric`.

    ``status`` is that of its worst replication: ``ok``; ``stalled`` or ``deadlocked`` (it ran, and has values, but work was
    left waiting for good); ``failed`` (``error`` says why); ``timeout`` (its time ran out before every replication)."""

    def __init__(self, values, metrics, seeds, status, error, ends, asked):
        self.values, self._metrics, self.seeds, self.status, self.error, self.ends, self._asked = values, metrics, seeds, status, error, ends, asked

    @property
    def ok(self):
        return self.status == "ok"

    @property
    def metrics(self):
        """The metrics by name."""
        return dict(self._metrics)

    def __getitem__(self, name):
        try:
            return self._metrics[name]
        except KeyError:
            raise KeyError("no metric %r was asked for (%s)" % (name, ", ".join(self._metrics) or "none")) from None

    def __repr__(self):
        return "<%s %s: %s>" % (self.values, self.status, self.error or ", ".join("%s = %r" % m for m in self._metrics.items()))


class Results(list):
    """The results of :meth:`Model.run_many`, in the order of the points."""

    def to_records(self):
        """A dictionary per point, for ``pandas.DataFrame(results.to_records())``."""
        rows = []
        for r in self:
            row = dict(r.values)
            for name, m in r._metrics.items():
                row[name], row[name + " half_width"] = m.mean, m.half_width
            row["status"] = r.status
            rows.append(row)
        return rows


def load(path, runner=None, threads=None, strict=False):
    """The model of the file the editor wrote.

    ``runner``: the program that simulates; without it, it is looked for (see :func:`find_runner`).
    ``threads``: runs at a time (without it, half the processors). Give 1 when several processes evaluate at once.
    ``strict``: refuse a runner built from another version of the engine than the editor that wrote the file; without it,
    it is a warning."""
    model = Model(path, runner, threads, strict)
    model.open()
    return model


class Model:
    """A model kept loaded in a runner. Use :func:`load`.

    It may be shared by threads (their requests wait for each other) and sent to other processes, where it starts a runner
    of its own at its first use."""

    def __init__(self, path, runner=None, threads=None, strict=False):
        self.path = os.path.abspath(path)
        self._options = runner, threads, strict
        self._session = None
        self._lock = threading.RLock()
        self._warned = False
        self._digest = None   # of the file, once loaded: the runner may start again, and the model has to be the same
        self._description = None
        #: What the model runs for, its warm-up and its unit of time, once loaded.
        self.horizon = self.warmup = self.time_unit = None
        #: The version (fingerprint) of the engine that simulates, and that of the editor that wrote the file.
        self.engine = self.written_by = None

    def __reduce__(self):   # in another process, one model for all that are sent to it: a pool sends one with each task
        return _received, (self.path, self._options, self._digest)

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.close()

    def __repr__(self):
        return "<SimuLean model %s>" % os.path.basename(self.path)

    # ── the runner ──────────────────────────────────────────────────────

    def open(self):
        """Starts the runner and loads the model, if it is not running. Every method does it by itself."""
        if self._session is not None and self._session.pid != os.getpid():   # a forked process: the runner is its parent's
            self._session, self._lock = None, threading.RLock()
        with self._lock:
            if self._session is not None and self._session.alive:
                return
            runner, _, strict = self._options
            if not os.path.isfile(self.path):
                raise RequestRefused("no model file %s" % self.path)
            with open(self.path, "rb") as f:
                digest = hashlib.sha256(f.read()).hexdigest()
            if self._digest not in (None, digest):
                raise SimuLeanError("the model file %s has changed since it was loaded: load it again, to know which results are of which model" % self.path)
            session = _Session(find_runner(runner, self.path))
            try:
                try:
                    loaded = session.ask({"kind": "load", "file": self.path})
                except RequestRefused as e:
                    if str(e).startswith("Unknown request"):
                        raise SimuLeanError("the runner %s is of a version that cannot keep a model loaded. Export the model again from the editor, "
                                            "which makes its own ready, or give another (runner=)." % session.program) from None
                    raise
                self.horizon, self.warmup, self.time_unit = loaded["horizon"], loaded["warmup"], loaded["timeUnit"]
                self.engine, self.written_by = loaded["engine"], loaded["writtenBy"]
                if self.written_by and self.written_by != self.engine:
                    version = lambda d, key: "SimuLean %s, " % d[key] if d.get(key) else ""
                    text = ("the model was written with %sengine %s and %s simulates with %sengine %s: the results may differ from the editor's. "
                            "Use the runner of the same version, or export the model again."
                            % (version(loaded, "madeWith"), self.written_by, session.program, version(loaded, "simulean"), self.engine))
                    if strict:
                        raise RequestRefused(text)
                    if not self._warned:
                        warnings.warn(text, stacklevel=3)
                    self._warned = True
                self._tell(loaded)
            except BaseException:
                session.kill()
                raise
            self._session, self._digest = session, digest

    def close(self):
        """Ends the runner. The model can still be used: it starts another."""
        session, self._session = self._session, None
        if session is not None and session.pid == os.getpid():
            session.close()

    def _ask(self, request, timeout=None, each=None):
        deadline = None if timeout is None else time.monotonic() + timeout
        if self._session is not None and self._session.pid != os.getpid():
            self._session, self._lock = None, threading.RLock()
        with self._lock:
            self.open()
            session = self._session   # another thread may close the model meanwhile
            if session is None:
                raise SimuLeanError("the model was closed by another thread")
            try:
                answer = session.ask(request, deadline, each)
            except RequestRefused:
                raise
            except BaseException:
                # out of time, interrupted, or the runner is gone: a run cannot be stopped half-way, the program can
                session.kill()
                self._session = None
                raise
            self._tell(answer)
            return answer

    @staticmethod
    def _tell(answer):
        for text in answer.get("warnings") or ():
            warnings.warn(text, stacklevel=4)

    # ── what the model has ──────────────────────────────────────────────

    def parameters(self, having=""):
        """What can be set, a dictionary each: ``path``, ``label``, ``kind`` (integer, real, bool, choice, text), ``value``
        (the model's), and ``min`` and ``max`` (a suggestion, not a limit), ``options`` or ``length`` where they apply.
        ``having``: only those with this text in the path."""
        return [p for p in self._described()["parameters"] if having.lower() in p["path"].lower()]

    def metrics(self, having=""):
        """What can be read, a dictionary each: ``path`` and ``value``, that of one run of the model as it is."""
        return [m for m in self._described()["metrics"] if having.lower() in m["path"].lower()]

    def _described(self):
        if self._description is None:
            self._description = self._ask({"kind": "describe"})
            for m in self._description["metrics"]:
                m["value"] = _number(m["value"])
        return self._description

    # ── running ─────────────────────────────────────────────────────────

    def run(self, values=None, metrics=(), replications=1, seed=1, horizon=None, warmup=None, confidence=0.95, timeout=None):
        """Runs the model with some values changed and returns its :class:`Result`.

        ``values``: ``{path: value}``; what is not named keeps the model's.
        ``metrics``: ``{name: path}``, or the paths alone.
        ``replications``, ``seed``: the replications use seed, seed + 1, … The same seeds for every point (as here, unless
        you change them) make the comparison between points finer. A search always on the same ones may also end up choosing
        what suits them: evaluate what it chooses with others.
        ``horizon``, ``warmup``: other than the model's. ``timeout``: seconds of real time.

        Raises :class:`RunFailed` when it cannot be run or does not end in time, :class:`RequestRefused` for a name the model does
        not have."""
        result = self.run_many([values or {}], metrics, replications, seed, horizon, warmup, confidence, timeout)[0]
        if result.status in ("failed", "timeout"):
            raise RunFailed(result.error, result)
        return result

    def run_many(self, points, metrics=(), replications=1, seed=1, horizon=None, warmup=None, confidence=0.95, timeout=None):
        """Runs many points, in parallel, and returns their :class:`Results` in the same order. A point that fails, or that the time
        does not reach, comes back with its ``status``: the others are not lost."""
        points = [dict(p) for p in points]
        named = _named(metrics)
        asked = {
            "metrics": dict(zip(_identifiers(named), named.values())), "replications": _whole(replications, "replications"), "seed": _whole(seed, "seed"), "threads": self._options[1] or 0,
            "horizon": -1 if horizon is None else _plain(horizon, "horizon"), "warmup": -1 if warmup is None else _plain(warmup, "warmup"), "confidence": confidence,
        }
        if asked["replications"] < 1:
            raise ValueError("replications: at least 1")
        if not (-2 ** 31 <= asked["seed"] and asked["seed"] + asked["replications"] - 1 < 2 ** 31):
            raise ValueError("seed: the seeds of the replications go from -2147483648 to 2147483647")
        if horizon is not None and not horizon > 0:
            raise ValueError("horizon: more than 0")
        if warmup is not None and not warmup >= 0:
            raise ValueError("warmup: 0 or more")
        if not points:
            return Results()
        seeds = [asked["seed"] + r for r in range(asked["replications"])]
        runs = [[None] * len(seeds) for _ in points]

        t = [math.nan]

        def keep(run):
            runs[run["point"]][run["replication"] - 1] = run
            t[0] = _number(run["t"])

        cut = "failed", "the runner did not run it"
        try:
            self._ask(dict(asked, kind="evaluate", points=[_values(p) for p in points]), timeout, keep)
        except _TimeOut:
            cut = "timeout", "not finished within %g s" % timeout
        except _RunnerEnded as e:   # what it had answered is kept
            cut = "failed", "not finished: %s" % e
        return Results(self._result(p, r, asked, list(named), seeds, t[0], cut) for p, r in zip(points, runs))

    @staticmethod
    def _result(values, runs, asked, names, seeds, t, cut):
        none = [math.nan] * len(names)
        table = [none if r is None or "values" not in r else [_number(v) for v in r["values"]] for r in runs]
        metrics = collections.OrderedDict((name, Metric([row[i] for row in table], t)) for i, name in enumerate(names))
        errors = [r["error"] for r in runs if r and "error" in r]
        if errors:
            status, error = "failed", errors[0]
        elif None in runs:
            status, error = cut
        else:
            status, error = next((s for s in ("deadlocked", "stalled") if any(r.get(s) for r in runs)), "ok"), None
        return Result(values, metrics, seeds, status, error, [r.get("end") if r else None for r in runs], asked)

    def save(self, path, results, names=None, timeout=None):
        """Writes results as a file that the editor opens (SimuLean window > Results > Open...), with every statistic of every
        element. The points are run again to record them, with the same seeds and so the same numbers: after a long search, save the few that matter.

        ``results``: a :class:`Result` or several, asked for with the same metrics, replications and settings, whichever call they come from.
        ``names``: a name for each, to read in the charts (without it, its values)."""
        results = [results] if isinstance(results, Result) else list(results)
        if not results:
            raise ValueError("no results to save")
        if any(r._asked != results[0]._asked for r in results):
            raise ValueError("the results were asked for with different metrics, replications, seed or settings: save them apart")
        if names is not None and len(names) != len(results):
            raise ValueError("%d names for %d results" % (len(names), len(results)))
        path = os.path.abspath(path)
        try:
            self._ask(dict(results[0]._asked, kind="save", file=path, model=os.path.splitext(os.path.basename(self.path))[0],
                           names=[str(n) for n in names or ()], points=[_values(r.values) for r in results]), timeout)
        except _TimeOut:
            raise SimuLeanError("not saved within %g s" % timeout) from None
        return path


_here = {}


def _received(path, options, digest):
    """The model of this process for one sent from another."""
    key = path, options, digest
    if key not in _here:
        _here[key] = Model(path, *options)
        _here[key]._digest = digest
    return _here[key]


# ── finding the runner ──────────────────────────────────────────────────


def find_runner(given=None, model=None):
    """The runner's path: the one given (the program, its folder, or a Unity project with SimuLean, which keeps one); else the environment variable SIMULEAN_RUNNER; else one beside the model file or
    this module; else the one the editor keeps in the project the model file, this module or the current folder is in (the one of
    the version that wrote the file, if there is); else ``simulean`` on the PATH."""
    name = "simulean.exe" if os.name == "nt" else "simulean"
    written_by = _written_by(model) if model else None
    for text, source in (given, "runner"), (os.environ.get("SIMULEAN_RUNNER"), "SIMULEAN_RUNNER"):
        if text:
            path = (_kept_in(text, name, written_by) or os.path.join(text, name)) if os.path.isdir(text) else text
            if not os.path.isfile(path):
                raise RunnerNotFound("%s: there is no file %s" % (source, path))
            return os.path.abspath(path)
    folders = []
    for f in (os.path.dirname(os.path.abspath(model)) if model else None, os.path.dirname(os.path.abspath(__file__)), os.getcwd()):
        if f and f not in folders:
            folders.append(f)
    for f in folders:
        if os.path.isfile(os.path.join(f, name)):
            return os.path.join(f, name)
    for f in folders:
        while True:
            kept = _kept_in(f, name, written_by)
            if kept:
                return kept
            up = os.path.dirname(f)
            if up == f:
                break
            f = up
    on_path = shutil.which("simulean")
    if on_path:
        return on_path
    raise RunnerNotFound(
        "the runner (%s) was not found. Looked beside the model and this module, in the Unity project they are in, and on the PATH. Download it from "
        "https://github.com/simulean/SimuLean/releases (SimuLeanRunner-<version>-<system>.zip), unzip it, and give its path: simulean.load(..., runner=...) "
        "or the environment variable SIMULEAN_RUNNER." % name)


def _kept_in(project, name, written_by):
    """The runner the editor keeps in a project: the one built for the version that wrote the model, else the release's, else the
    last built."""
    def there(folder, of_this=""):
        versions = os.listdir(folder) if os.path.isdir(folder) else ()
        return sorted((os.path.join(folder, v, name) for v in versions if v.startswith(of_this) and os.path.isfile(os.path.join(folder, v, name))), key=os.path.getmtime)

    built = os.path.join(project, "Library", "SimuLeanRunner")
    system = {"win32": "win-", "darwin": "osx-"}.get(sys.platform, "linux-")
    found = (written_by and there(built, written_by)) or there(os.path.join(project, "SimuLeanRunner"), system) or there(built)
    return found[-1] if found else None


def _written_by(model):
    try:
        with open(model, encoding="utf-8-sig") as f:
            return json.load(f).get("engine")
    except (OSError, ValueError, AttributeError):
        return None   # the runner will say what is wrong with it


# ── the exchange with the runner ────────────────────────────────────────


class _TimeOut(Exception):
    pass


class _Session:
    """A runner under way: a line of JSON for each request on its input, one or more for each answer on its output."""

    def __init__(self, program):
        self.program, self.pid = program, os.getpid()
        # Ctrl+C is for this program, which decides what to do with the runner
        flags = {"creationflags": subprocess.CREATE_NO_WINDOW} if os.name == "nt" else {"start_new_session": True}
        # the runner ends with its parent, also when that is killed in the middle of a run
        command = (["dotnet"] if program.endswith(".dll") else []) + [program, "serve", "--parent", str(self.pid)]
        try:
            self.process = subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, encoding="utf-8", **flags)
        except OSError as e:
            raise RunnerNotFound("%s could not be started: %s" % (program, e)) from e
        self.lines, self.said, self.count = queue.Queue(), collections.deque(maxlen=30), 0
        # both outputs read as they come: a full pipe would stop the runner
        # (nothing of the session in the threads: they would keep it, and its runner, once the model is dropped)
        self.threads = [threading.Thread(target=_read, args=(self.process.stdout, self.lines.put, True), daemon=True),
                        threading.Thread(target=_read, args=(self.process.stderr, self.said.append, False), daemon=True)]
        for thread in self.threads:
            thread.start()
        try:
            self._next(time.monotonic() + 60)
        except _TimeOut:
            self.kill()
            raise SimuLeanError("%s did not answer in a minute" % program) from None
        except BaseException:
            self.kill()
            raise

    @property
    def alive(self):
        return self.process.poll() is None

    def _next(self, deadline):
        while True:
            left = 0.25 if deadline is None else min(0.25, deadline - time.monotonic())
            try:
                # short waits: on Windows a long one does not hear Ctrl+C
                line = self.lines.get(timeout=left) if left > 0 else self.lines.get_nowait()
                break
            except queue.Empty:
                if left <= 0:
                    raise _TimeOut() from None
        if line is None:
            raise _RunnerEnded("the runner ended unexpectedly. The last it said:\n" + "\n".join(self.said))
        return json.loads(line)

    def ask(self, request, deadline=None, each=None):
        self.count += 1
        id = str(self.count)
        try:
            self.process.stdin.write(json.dumps(dict(request, id=id), allow_nan=False) + "\n")
            self.process.stdin.flush()
        except OSError as e:
            raise _RunnerEnded("the runner has ended (%s). The last it said:\n%s" % (e, "\n".join(self.said))) from e
        while True:
            answer = self._next(deadline)
            if answer.get("id") != id:
                continue
            if answer["kind"] == "error":
                raise RequestRefused(answer["message"])
            if answer["kind"] != "evaluation":
                return answer
            each(answer)

    def close(self):
        try:
            self.process.stdin.write('{"kind": "exit"}\n')
            self.process.stdin.flush()
            self.process.wait(5)
        except (OSError, ValueError, subprocess.TimeoutExpired):
            pass
        self.kill()

    def kill(self):
        if self.alive:
            self.process.kill()
        self.process.wait()
        for thread in self.threads:
            thread.join(2)
        for pipe in self.process.stdin, self.process.stdout, self.process.stderr:
            try:
                pipe.close()
            except (OSError, ValueError):
                pass

    def __del__(self):
        if getattr(self, "process", None) is not None and self.pid == os.getpid() and self.alive:
            self.process.kill()
            self.process.wait()


def _read(pipe, take, tell_the_end):
    try:
        for line in pipe:
            take(line.rstrip())
    except (OSError, ValueError):
        pass   # closed while it was read
    if tell_the_end:
        take(None)


# ── values ──────────────────────────────────────────────────────────────


def _number(v):
    return math.nan if v is None else float(v)


def _plain(v, path):
    """A value as JSON has it; numpy's numbers and arrays included."""
    if hasattr(v, "tolist"):
        v = v.tolist()
    if isinstance(v, (list, tuple)):
        return [_plain(x, path) for x in v]
    if isinstance(v, float) and not math.isfinite(v):
        raise ValueError("%r: %r is not a value" % (path, v))
    if v is None or not isinstance(v, (bool, int, float, str)):
        raise TypeError("%r: a value is a number, a text, a bool or a list of numbers, not %r" % (path, v))
    return v


def _values(point):
    return {str(k): _plain(v, k) for k, v in point.items()}


def _whole(v, name):
    v = _plain(v, name)
    if v != int(v):
        raise ValueError("%s: a whole number" % name)
    return int(v)


def _identifiers(names):
    """The names as words of letters, digits and _, each one different."""
    made = []
    for name in names:
        n, plain = 1, None
        base = re.sub(r"\W", "_", re.sub(r"^(?=\d)|^$", "_", name), flags=re.ASCII)
        while plain is None or plain in made:
            plain = base if n == 1 else "%s_%d" % (base, n)
            n += 1
        made.append(plain)
    return made


def _named(metrics):
    if isinstance(metrics, str):
        metrics = [metrics]
    return {str(k): v for k, v in metrics.items()} if hasattr(metrics, "items") else {m: m for m in metrics}
