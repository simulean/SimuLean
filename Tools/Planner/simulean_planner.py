"""Write a SimuLean planner in Python: one function that is given the state of a team and says who does what.

    from simulean_planner import serve

    def nearest_first(state):
        plan, free = {}, [m for m in state.members if m.free]
        for task in state.tasks:                                   # in the team's order
            able = [m for m in free if m.id in task.eligible]
            if able:
                best = min(able, key=lambda m: state.empty_time(m, task, unknown=float("inf")))
                plan[best.id] = [task.id]
                free.remove(best)
        return plan

    if __name__ == "__main__":
        serve(nearest_first)

SimuLean starts the script once it is registered on the machine and asks it at every tick of the team with a free member
and waiting work. Only the first task of each free member is given; the rest of a sequence keeps work for somebody, and is
asked again at the next tick. A task named nowhere is left for later.

Nothing but Python is needed. Once ``serve`` is called, ``print`` and what a solver writes go to the error stream, so they do not break the exchange.

From a terminal, without SimuLean:

    python my_planner.py --save FOLDER          (as an argument of the registered program) keeps every question in a file
    python my_planner.py --replay FILE [FILE…]  plans the kept questions and prints the plans
"""

import inspect
import json
import math
import os
import random
import re
import sys
import traceback

__all__ = ["serve", "Plan", "NO_PLAN", "Wait", "Go", "Round", "State", "Member", "Task", "Traffic", "Vehicle", "Run", "PlannerError"]
__version__ = "0.1.0"

PROTOCOL = 0


class PlannerError(Exception):
    """What a planner returned is not a plan."""


class Plan:
    """A plan with more to say than who does what: its status, its value and the bound proved, by the planner's own measure.
    ``ways``, for a planner that reads the traffic: ``{member: [nodes]}``, another way for a member that is on the move, from the
    next node it gets to (``vehicle.next``, or ``at`` when it waits) to where it goes (the last of ``vehicle.way``).
    ``ask_again_at``: a time after ``state.now`` to be asked again if nothing happens before, for work left out because it is too
    early for it (it opens at ``task.not_before``)."""

    def __init__(self, tasks=None, status="Feasible", objective=None, bound=None, left_out=(), ways=None, ask_again_at=None):
        self.tasks, self.status, self.objective, self.bound, self.left_out = tasks or {}, status, objective, bound, left_out
        self.ways = ways or {}
        self.ask_again_at = ask_again_at


#: The answer of a planner that has no plan this time: the team's own batch assigns the work of this tick.
NO_PLAN = Plan(status="NoPlan")


class Wait:
    """In a member's list, in place of a task of ``state.announced``: how long the member may wait for it, when it comes first.
    Without it, as long as the team allows after the time it is expected to be ready."""

    def __init__(self, task, until):
        self.task, self.until = task, until


class Go:
    """In a member's list, in place of a task, for a planner that reads the traffic: the ways its member is to take, as lists of
    nodes from the first to the last. ``empty``: from where the member is then to the pickup; ``loaded``: from there to the drop
    (None: the shortest). ``until``: as in ``Wait``."""

    def __init__(self, task, empty=None, loaded=None, until=None):
        self.task, self.empty, self.loaded, self.until = task, empty, loaded, until


class Round:
    """In a member's list, in place of a task, for a planner that reads the rounds: one trip with several loads. ``stops``: in
    order, pairs ``("pickup", task)`` and ``("drop", task)``. Its loads have a ``size``, together never more than the member's
    ``capacity``, and none of them is in ``state.announced``. ``tasks``: their ids, as they are first named."""

    def __init__(self, stops):
        self.stops = [(kind, _id(task)) for kind, task in stops]
        for kind, _ in self.stops:
            if kind not in ("pickup", "drop"):
                raise PlannerError(f"a stop of a round is a 'pickup' or a 'drop', not {kind!r}")
        self.tasks = list(dict.fromkeys(task for _, task in self.stops))

    def __repr__(self):
        return f"<round {' '.join(('+' if kind == 'pickup' else '-') + task for kind, task in self.stops)}>"


class Member:
    """A member of the team. ``state`` is ``free``, ``busy`` or ``stopped``; ``free_at`` and ``free_place`` say when and where it
    is expected to be free (None: unknown)."""

    def __init__(self, o):
        self.id, self.cls, self.state = o["id"], o["class"], o["state"]
        self.free_at, self.free_place, self.in_hand = o.get("freeAt"), o.get("freePlace"), o.get("inHand") or []
        #: with reads=["rounds"]: where it goes by itself while it is given nothing (None: it stays)
        self.idle_place = o.get("idlePlace")
        #: with reads=["absences"]: its next planned stop, or the one it is in (None: none known)
        self.absent_from, self.absent_until = o.get("absentFrom"), o.get("absentUntil")
        self.finishes_first = o.get("finishesFirst", False)
        #: with reads=["charge"]: its battery (0 to 1), the charge under which it goes to charge after a task, and the time a
        #: charge from now would take (None: no battery)
        self.charge, self.charge_below, self.charge_time = o.get("charge"), o.get("chargeBelow"), o.get("chargeTime")
        #: with reads=["rounds"]: how much it carries at once, in the unit of the sizes (None: one load per trip)
        self.capacity = o.get("capacity")

    @property
    def free(self):
        return self.state == "free"

    def __repr__(self):
        return f"<{self.id} {self.state} at {self.free_place}, {self.free_at}>"


class Task:
    """Work that waits for one member: from ``pickup`` to ``drop`` (places), or at ``pickup`` when it is not a transport.
    ``source`` and ``target`` are the elements it comes from and goes to; ``eligible`` holds the ids of the members that may
    do it; a higher ``priority`` goes first. Work of ``state.announced`` is not ready yet: ``ready_at`` is when it is expected
    to be (None: it waits already), and ``asked_at`` is None."""

    def __init__(self, o):
        self.id, self.kind, self.pickup, self.drop = o["id"], o["kind"], o.get("pickup"), o.get("drop")
        self.source, self.target, self.asked_at, self.priority = o.get("from"), o.get("to"), o.get("askedAt"), o.get("priority")
        #: when it should have ended (None: it has no due time)
        self.due = o.get("due")
        #: where it goes takes it from then on: a member that comes before waits there (None: at any time)
        self.not_before = o.get("notBefore")
        #: with reads=["rounds"]: how much of its member's capacity its load takes (None: it cannot go in a round)
        self.size = o.get("size")
        self.eligible, self.ready_at = o["eligible"], o.get("readyAt")
        self._own = o

    def __repr__(self):
        return f"<{self.id} {self.kind} {self.pickup} to {self.drop}>"


class Vehicle:
    """A vehicle on the network, of the team or of another one. ``state``: ``idle``, ``working``, ``driving``, ``waiting`` (with a
    way ahead, for room or for a crossing) or ``stopped``. It stands on the node ``at``, or left it for ``next``, where it is
    expected at ``next_at`` (None: unknown); ``way`` holds the nodes still ahead of it. A track takes it its length over
    ``speed`` (``speed_loaded`` with a load), or over the track's limit when that is lower; it gives a node up ``reach`` after leaving it."""

    def __init__(self, o):
        self.id, self.state, self.at, self.next, self.next_at = o["id"], o["state"], o.get("at"), o.get("next"), o.get("nextAt")
        self.way, self.loaded, self.reach = o.get("way") or [], o.get("loaded", False), o.get("reach") or 0.0
        self.speed, self.speed_loaded = o.get("speed"), o.get("speedLoaded")

    def __repr__(self):
        return f"<{self.id} {self.state} at {self.at}, ahead {self.way}>"


class Traffic:
    """The network and who is on it now. ``nodes``: by id, dictionaries with ``x``, ``y``, ``z``, ``capacity`` (vehicles at once;
    None: any number), ``closed`` (a level crossing nobody may enter now) and ``held`` (the ids of the vehicles that hold it).
    ``tracks``: ``{from: {to: {length, max_speed, capacity, held, wait, wait_at}}}``, one per direction, the form a graph library takes
    (``networkx.DiGraph(state.traffic.tracks)``); the two directions share their capacity and what holds them. ``wait``: how long
    vehicles wait lately before entering it (the mean of the last 10, and of those waiting now for longer; None: nobody has
    asked for it), as last known at ``wait_at``. ``max_speed``: nobody goes faster on it, whatever its own speed (None: no
    limit); ``time(a, b, speed)`` is what it takes. ``zones``: by
    id, groups of nodes with ``nodes``, ``capacity`` and ``held``. ``vehicles``: by id, the other teams' included."""

    def __init__(self, o):
        def told(x, *rest):
            return {**{k: x[k] for k in rest}, "capacity": x.get("capacity"), "held": x.get("held") or []}
        self.nodes = {n["id"]: {**told(n, "x", "y", "z"), "closed": n.get("closed", False)} for n in o["nodes"]}
        self.tracks = {id: {} for id in self.nodes}
        for t in o["tracks"]:
            self.tracks[t["from"]][t["to"]] = {**told(t, "length"), "max_speed": t.get("maxSpeed"), "wait": t.get("wait"), "wait_at": t.get("waitAt")}
        self.zones = {z["id"]: told(z, "nodes") for z in o.get("zones") or []}
        self.vehicles = {v["id"]: Vehicle(v) for v in o["vehicles"]}

    def time(self, a, b, speed):
        """What the track from ``a`` to ``b`` takes a vehicle that goes at ``speed``, or at the track's limit when that is lower."""
        track = self.tracks[a][b]
        return track["length"] / min(speed, track["max_speed"] or speed)


class Run:
    """The run being planned: ``team``, ``seed``, ``seconds_per_unit`` (of the model's time) and ``params``."""

    def __init__(self, team="", seed=0, seconds_per_unit=1.0, params=None):
        self.team, self.seed, self.seconds_per_unit, self.params = team, seed, seconds_per_unit, dict(params or {})


class State:
    """What is known when the plan is asked for. All times are expected ones, in the model's units; unknown is None."""

    def __init__(self, message, run, memory, rng):
        self.now, self.period, self.number = message["now"], message["period"], message["seq"]
        self.members = [Member(m) for m in message["members"]]
        self.tasks = [Task(t) for t in message["tasks"]]
        #: work that is not ready yet, for a planner served with reads=["announced"]. A free member whose first task is one of
        #: these goes where it starts and waits there; work that waits already is in ``tasks``, under the same id
        self.announced = [Task(t) for t in message.get("announced") or []]
        #: loads that are ready and wait for room where they go, with reads=["blocked"]: to know, not to give
        self.blocked = [Task(t) for t in message.get("blocked") or []]
        #: the network and the vehicles on it (a ``Traffic``), with reads=["traffic"] in a team under traffic control; else None
        self.traffic = Traffic(message["traffic"]) if message.get("traffic") else None
        #: when the plan takes effect: now, or later in a team whose plans take time. The members are told as they will be then
        self.applies_at = message.get("appliesAt", self.now)
        #: the tasks over since the last question: dictionaries with id, how (done, cancelled, withdrawn) and outsidePlan
        self.closed = message.get("closed") or []
        #: the last plan, {member: [tasks]} (empty at first), its rounds as ``Round``: where to start from
        self.last = {m: [_last(t) for t in given]
                     for m, given in ((message.get("last") or {}).get("plan") or {}).items()}
        self.run, self.params = run, run.params
        #: a dictionary of the planner's own, kept from one question to the next and empty at the start of each run. Nothing may
        #: be kept anywhere else: the script serves many runs, and what one leaves behind would change the next
        self.memory = memory
        #: a random generator of this run: the same seed of the model, the same numbers
        self.random = rng
        self.message = message
        self._times = message.get("times") or {}
        self._index = {name: {p: i for i, p in enumerate(c["places"])} for name, c in self._times.items()}
        self._member = {m.id: m for m in self.members}
        self._task = {t.id: t for t in self.tasks + self.announced}

    def member(self, id):
        return self._member[id]

    def task(self, id):
        return self._task[id]

    def places(self, member):
        """The places the times are given between."""
        return self._times[member.cls]["places"]

    def matrix(self, member, which="empty"):
        """The matrix between ``places(member)``: ``empty`` or ``loaded`` times, or ``distance`` (None: unknown, or no way)."""
        return self._times[member.cls][which]

    def _between(self, member, which, a, b, unknown):
        if a is None or b is None or a == b:   # nowhere in particular
            return 0.0
        index = self._index[member.cls]
        v = self._times[member.cls][which][index[a]][index[b]] if a in index and b in index else None
        return unknown if v is None else v

    def empty_time(self, member, to, start=None, unknown=None):
        """The time ``member`` takes to reach ``to`` (a task: its pickup; or a place) without a load, from ``start`` (a task:
        its drop; or a place), or from where it is or will be free."""
        return self._between(member, "empty", _place(start, "drop", member.free_place), _place(to, "pickup"), unknown)

    def loaded_time(self, member, to, start=None, unknown=None):
        """The time ``member`` takes with something on board to reach ``to`` (a task: its drop; or a place) from ``start`` (a task:
        its pickup; or a place). With a task and no ``start``: its own move, from its pickup to its drop, which may have a time of
        its own."""
        if isinstance(to, Task) and start is None:
            if "work" in to._own:
                return 0.0
            if "travel" in to._own:
                return unknown if to._own["travel"] is None else to._own["travel"]
            start = to
        return self._between(member, "loaded", _place(start, "pickup"), _place(to, "drop"), unknown)

    def handling(self, member, task):
        """The times ``member`` takes to load ``task`` and to unload it (None: unknown); the work and 0 when it is no transport."""
        if "work" in task._own:
            return task._own["work"], 0.0
        times = self._times[member.cls]
        return task._own.get("load", times["load"]), task._own.get("unload", times["unload"])

    def distance(self, member, to, start=None, unknown=None):
        """The same as a distance."""
        return self._between(member, "distance", _place(start, "drop", member.free_place), _place(to, "pickup"), unknown)

    def duration(self, member, task, unknown=None):
        """The time ``task`` takes ``member`` once it is there: load, loaded move and unload, or the work. Without the wait for
        its ``not_before``."""
        parts = [*self.handling(member, task), self.loaded_time(member, task)]
        return unknown if any(p is None for p in parts) else sum(parts)


def _place(x, end, otherwise=None):
    return otherwise if x is None else getattr(x, end) if isinstance(x, Task) else x


def _last(entry):
    if not isinstance(entry, dict):
        return entry
    return Round([next(iter(s.items())) for s in entry["stops"]]) if "stops" in entry else entry["task"]


# ── the exchange ─────────────────────────────────────────────────────────────

def _id(x):
    x = getattr(x, "id", x)
    if not isinstance(x, str):
        raise PlannerError(f"{x!r} is not the id of a member or a task")
    return x


def check_plan(state, plan):
    """What SimuLean would refuse of ``plan`` (``{member: [tasks]}`` or a ``Plan``), or None: a member or a task that does not
    exist, a task given twice or to a member that may not do it, a round that cannot be made, a time to be asked again that is
    over. The ways (``Go``, ``ways``) are not looked at. ``--replay`` calls it."""
    plan = plan if isinstance(plan, Plan) else Plan(plan)
    if str(plan.status).lower() not in ("optimal", "feasible", "noplan"):
        return f"the status {plan.status!r} is not one of Optimal, Feasible, NoPlan"
    if plan.status.lower() == "noplan":
        return None
    if plan.ask_again_at is not None and plan.ask_again_at <= state.now:
        return f"the plan wants to be asked again at {plan.ask_again_at}, and it is {state.now} already"
    given = {}
    for m, entries in plan.tasks.items():
        member = state._member.get(_id(m))
        if member is None:
            return f"the plan names the member {_id(m)!r}, which the team does not have"
        for entry in entries:
            for id in entry.tasks if isinstance(entry, Round) else [_id(getattr(entry, "task", entry))]:
                task = state._task.get(id)
                if task is None:
                    return f"the plan gives {member.id!r} the task {id!r}, which is neither waiting nor announced"
                if id in given:
                    return f"the plan gives the task {id!r} to {given[id]!r} and again to {member.id!r}"
                if member.id not in task.eligible:
                    return f"the plan gives {member.id!r} the task {id!r}, which it may not do"
                given[id] = member.id
            wrong = _round_problem(state, member, entry) if isinstance(entry, Round) else None
            if wrong:
                return f"the plan gives {member.id!r} a round {wrong}"
    for id in map(_id, plan.left_out):
        if id not in state._task:
            return f"the plan leaves out the task {id!r}, which is neither waiting nor announced"
        if id in given:
            return f"the plan both leaves out the task {id!r} and gives it to {given[id]!r}"
    return None


def _round_problem(state, member, round):
    if not round.stops:
        return "without stops"
    if member.capacity is None:
        return "and it carries one load per trip (its team has no capacity, or the planner does not say that it reads the rounds)"
    aboard, picked = {}, set()
    at = None
    for kind, id in round.stops:
        task = state.task(id)
        start, at = at, task.drop if kind == "drop" else task.pickup
        if kind == "drop":
            if aboard.pop(id, None) is None:
                return f"that drops the task {id!r} " + ("twice" if id in picked else "before it picks it up")
            if state._between(member, "distance", start, at, None) is None:
                return f"that goes from {start!r} to {at!r}, and there is no way"
            continue
        if id in picked:
            return f"that picks up the task {id!r} twice"
        if task.ready_at is not None:
            return f"with the task {id!r}, which is not ready yet"
        if task.size is None:
            return f"with the task {id!r}, which goes alone (its size is not told)"
        picked.add(id)
        aboard[id] = task.size
        if sum(aboard.values()) > member.capacity * (1 + 1e-9):
            return f"that carries {sum(aboard.values())} after it picks up the task {id!r}, and its capacity is {member.capacity}"
        if state._between(member, "distance", start, at, None) is None:
            return f"that goes from {start!r} to {at!r}, and there is no way"
    return f"that never drops the task {next(iter(aboard))!r}" if aboard else None


def _answer(result, seq, run, state=None):
    if result is None:
        raise PlannerError("the planner returned nothing: return {member: [tasks]}, {} to leave everything out, or NO_PLAN")
    plan = result if isinstance(result, Plan) else Plan(result)
    if not isinstance(plan.tasks, dict):
        raise PlannerError(f"a plan is a dictionary {{member: [tasks]}}, not a {type(plan.tasks).__name__}")
    tasks = {}
    for m, given in plan.tasks.items():
        if isinstance(given, (str, Task, Wait, Go, Round)):
            raise PlannerError(f"the tasks of {_id(m)!r} must be a list")
        tasks[_id(m)] = [_entry(t) for t in given]
    if isinstance(plan.left_out, str):
        raise PlannerError("what the plan leaves out must be a list of tasks")
    wrong = check_plan(state, plan) if state else None
    if wrong:
        raise PlannerError(wrong)
    return {"type": "answer", "run": run, "seq": seq, "status": plan.status, "objective": _number(plan.objective), "bound": _number(plan.bound),
            "askAgainAt": _number(plan.ask_again_at),
            "plan": tasks, "leftOut": [_id(t) for t in plan.left_out], "ways": {_id(m): list(w) for m, w in plan.ways.items()}}


def _entry(t):
    if isinstance(t, Round):
        return {"stops": [{kind: task} for kind, task in t.stops]}
    if isinstance(t, Go):
        o = {"task": _id(t.task), "waitUntil": _number(t.until), "emptyWay": t.empty, "loadedWay": t.loaded}
        return {k: list(v) if isinstance(v, (list, tuple)) else v for k, v in o.items() if v is not None}
    return {"task": _id(t.task), "waitUntil": _number(t.until)} if isinstance(t, Wait) else _id(t)


def _number(v):
    return None if v is None or not math.isfinite(v) else float(v)


class _Planner:
    def __init__(self, function, parameters):
        self.parameters = dict(parameters or {})
        self.function = function
        self.runs = {}
        self.starts = {}

    def start(self, m):
        run = Run(m.get("team"), m.get("seed", 0), m.get("secondsPerUnit", 1.0), {**self.parameters, **(m.get("parameters") or {})})
        self.runs[m["run"]] = (run, {}, random.Random(run.seed))
        self.starts[m["run"]] = {k: v for k, v in m.items() if k != "type"}

    def plan(self, m, check=False):
        number = m.get("run", 0)
        if number not in self.runs:   # a question kept in a file: a run of its own
            if "startRun" not in m:
                print("the question does not say the parameters of its run: planned with the script's own", file=sys.stderr, flush=True)
            self.start({**(m.get("startRun") or {}), "run": number})
        for field in ("seq", "now", "period", "members", "tasks", "times"):
            if field not in m:
                raise PlannerError(f"the question has no {field!r}")
        state = State(m, *self.runs[number])
        return _answer(self.function(state), m["seq"], number, state if check else None)


READS = ("announced", "absences", "charge", "blocked", "traffic", "rounds")


def serve(planner, parameters=None, name=None, version=None, reads=()):
    """Answers SimuLean with ``planner(state)`` until it closes the exchange. ``parameters``: the names and defaults (a
    number, True / False or a text) that a model may set, read in ``state.params``. ``reads``: what
    else it is to be told: ``"announced"`` (``state.announced``: work before it is ready; it is asked again when there is news
    of it), ``"blocked"`` (``state.blocked``), ``"absences"`` and ``"charge"`` (of each member), ``"traffic"`` (``state.traffic``),
    ``"rounds"`` (``member.capacity`` and ``task.size``: it may answer with ``Round``)."""
    if isinstance(reads, str):
        raise TypeError("reads is a list")
    for what in reads:
        if what not in READS:
            raise TypeError(f"reads has no {what!r}: it is any of {', '.join(READS)}")
    for key, value in (parameters or {}).items():
        if not isinstance(value, (bool, int, float, str)):
            raise TypeError(f"the default of the parameter {key!r} must be a number, True / False or a text")
    if len(inspect.signature(planner).parameters) != 1:
        raise TypeError("a planner is a function of one argument, the state")
    p = _Planner(planner, parameters)
    args = sys.argv[1:]
    if "--save" in args and args.index("--save") + 1 == len(args):
        raise SystemExit("--save needs a folder")
    folder = args[args.index("--save") + 1] if "--save" in args else None

    # the real input and output are kept for the exchange; whatever else is printed, by Python, by a solver or by a program
    # it starts, goes to the error stream, and nobody else reads the questions
    questions = os.fdopen(os.dup(0), "rb")
    answers = os.fdopen(os.dup(1), "wb")
    nothing = os.open(os.devnull, os.O_RDONLY)
    os.dup2(nothing, 0)
    os.close(nothing)
    os.dup2(2, 1)

    def say(message):
        answers.write(json.dumps(message, ensure_ascii=False, allow_nan=False).encode("utf-8") + b"\n")
        answers.flush()

    if "--replay" in args:
        # what SimuLean would refuse is told of each, and the end code is 1
        failed = False
        for path in args[args.index("--replay") + 1:]:
            try:
                with open(path, encoding="utf-8") as f:
                    p.runs.clear()   # each question is of a run of its own
                    say(p.plan(json.load(f), check=True))
            except Exception as e:
                if not isinstance(e, PlannerError):
                    traceback.print_exc()
                print(f"{path}: {type(e).__name__}: {e}", file=sys.stderr, flush=True)
                failed = True
        if failed:
            raise SystemExit(1)
        return

    for line in questions:
        try:
            m = json.loads(line.decode("utf-8-sig"))
            kind = m.get("type")
            if kind == "hello":
                say({"type": "hello", "version": PROTOCOL, "name": name or getattr(planner, "__name__", type(planner).__name__), "plannerVersion": version, "reads": list(reads),
                     "parameters": [{"name": k, "value": v} for k, v in p.parameters.items()]})
            elif kind == "startRun":
                p.start(m)
                say({"type": "ready", "run": m["run"]})
            elif kind == "plan":
                if folder:
                    os.makedirs(folder, exist_ok=True)
                    with open(os.path.join(folder, f"{re.sub(r'[^0-9A-Za-z_-]', '_', p.runs[m['run']][0].team or '' if m.get('run') in p.runs else '')}-{os.getpid()}-{m.get('run', 0)}-{m.get('seq', 0):05d}.json"), "wb") as f:
                        # with how its run began: planned again, it is with the same parameters
                        f.write(json.dumps({**m, "startRun": p.starts.get(m.get("run"), {})}, ensure_ascii=False).encode("utf-8"))
                say(p.plan(m))
            elif kind == "endRun":
                p.runs.pop(m["run"], None)
                p.starts.pop(m["run"], None)
                say({"type": "ended", "run": m["run"]})
            else:
                raise PlannerError(f"this package knows no message of the type {kind!r}")
        except Exception as e:
            traceback.print_exc()
            sys.stderr.flush()
            say({"type": "error", "message": f"{type(e).__name__}: {e}"})
