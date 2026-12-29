"""The best rounds for a few orders, as a MILP solved with HiGHS (``pip install scipy``): which loads go together, on which
vehicle and in what order it stops. The size grows fast: it is to know how far from the best another planner is, by the same
measure as ``SavingsRounds``, not to run a day of forty orders with.

    x[v, a, b] = 1   vehicle v goes from a to b, stops of its route (a = None: from where it is free)
    s[a]             when the loading or unloading at the stop a ends
    q[a]             what is on board after it
    l[i]             how late the load i is delivered

    minimise    the driving + wait * sum of (s[drop i] - now) + late * sum of l[i]
    subject to  every stop is made once, and by one vehicle its pickup and its drop
                a vehicle leaves a stop only if it came to it, and starts once at most
                s[b] >= s[a] + drive(a, b) + handling[b]      if x[v, a, b]
                s[drop i] >= s[pickup i] + ...                the pickup is before the drop
                s[drop i] >= not_before[i] + unloading
                size of what is on board <= q[b] <= capacity  if x[v, a, b]

From a drop to a pickup there are two arcs, the one without a load only when nothing is left on board; between any others it
counts the time with one.
"""

import os
import sys

import numpy as np
from scipy.optimize import Bounds, LinearConstraint, milp
from scipy.sparse import coo_matrix

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
from simulean_planner import NO_PLAN, Plan, Round, serve


def milp_rounds(state):
    vehicles = [v for v in state.members if v.free_at is not None and v.capacity]
    fits = lambda v, t: v.id in t.eligible and (t.size is None or t.size <= v.capacity * (1 + 1e-9))
    tasks = [t for t in state.tasks if any(fits(v, t) and state.empty_time(v, t) is not None
                                           and state.loaded_time(v, t) is not None for v in vehicles)][:state.params["loads"]]
    if not tasks:
        return NO_PLAN                                             # nothing it can plan: the team's own batch
    alone = [t.size is None for t in tasks]                        # nothing goes with it
    stops = [(kind, t) for kind in ("pickup", "drop") for t in tasks]
    place = [t.pickup if kind == "pickup" else t.drop for kind, t in stops]
    n = len(tasks)
    arcs, drives, empties = [], [], []                             # (v, a, b): a, b are places in stops; a = None from the start
    for v in vehicles:
        able = [a for a, (_, t) in enumerate(stops) if fits(v, t)]
        for b in able:
            for a in [None] + able:
                if a == b or (a is None and b >= n) or (a is not None and a == b + n):
                    continue                                       # it starts at a pickup; no drop goes back to its own
                if a is not None and a < n and b != a + n and (alone[a] or alone[b % n] or tasks[a].size + tasks[b % n].size > v.capacity * (1 + 1e-9)):
                    continue                                       # both would be on board
                if a is None:
                    drive = state.empty_time(v, place[b])
                elif a >= n and b < n:
                    drive = state.empty_time(v, place[b], start=place[a])
                    loaded = state.loaded_time(v, place[b], place[a])
                    if loaded is not None and loaded != drive:
                        arcs.append((v, a, b))
                        drives.append(loaded)
                    if drive is not None and loaded != drive:
                        empties.append(len(arcs))                  # only with nothing on board
                elif b == a + n:
                    drive = state.loaded_time(v, tasks[a])         # its own move, which may have a time of its own
                else:
                    drive = state.loaded_time(v, place[b], place[a])
                if drive is not None:
                    arcs.append((v, a, b))
                    drives.append(drive)
    x, cost, bound = solve(state, vehicles, tasks, arcs, np.array(drives), empties)
    if x is None:
        return NO_PLAN
    after = {(v.id, a): b for (v, a, b), one in zip(arcs, x) if one > 0.5}
    plan = {}
    for v in vehicles:
        at, aboard, trip = after.get((v.id, None)), 0, []
        while at is not None:
            trip.append((stops[at][0], stops[at][1]))
            aboard += 1 if at < n else -1
            if aboard == 0:                                        # nothing left on board: the round is over
                plan.setdefault(v.id, []).append(Round(trip) if len(trip) > 2 else trip[0][1])
                trip = []
            at = after.get((v.id, at))
    return Plan(plan, status="Optimal" if cost - bound <= 1e-6 * max(1, abs(cost)) else "Feasible", objective=cost, bound=bound)


def solve(state, vehicles, tasks, arcs, drives, empties):
    n, m = len(tasks), len(arcs)
    S, Q, L = m, m + 2 * n, m + 4 * n                              # where the columns s, q and l start
    now = state.applies_at
    start = min(v.free_at for v in vehicles)
    times = {v.id: [state.handling(v, t) for t in tasks] for v in vehicles}
    handling = {v: [load or 0.0 for load, _ in own] + [unload or 0.0 for _, unload in own] for v, own in times.items()}
    least = [min(own[b] for own in handling.values()) for b in range(2 * n)]
    opens = [t.not_before or start for t in tasks]
    longest = [max(drives[k] + handling[v.id][b] for k, (v, _, to) in enumerate(arcs) if to == b) for b in range(2 * n)]
    horizon = max([v.free_at for v in vehicles] + opens) + sum(longest)
    # the soonest each stop can end: a load goes from its pickup to its drop, at best straight
    straight = [min(state.loaded_time(v, t, unknown=0.0) + handling[v.id][i + n] for v in vehicles) for i, t in enumerate(tasks)]
    soonest = [min(v.free_at + state.empty_time(v, t, unknown=0.0) + handling[v.id][i] for v in vehicles) for i, t in enumerate(tasks)]
    soonest += [max(soonest[i] + straight[i], opens[i] + least[i + n]) for i in range(n)]
    most = max(v.capacity for v in vehicles) * (1 + 1e-9)
    rows, cols, values, low, high = [], [], [], [], []

    def add(terms, lo, hi=np.inf):
        for c, a in terms:
            rows.append(len(low))
            cols.append(c)
            values.append(a)
        low.append(lo)
        high.append(hi)

    into, out = {}, {}
    for k, (v, a, b) in enumerate(arcs):
        into.setdefault((v.id, b), []).append(k)
        out.setdefault((v.id, a), []).append(k)
    for b in range(2 * n):
        add([(k, 1) for v in vehicles for k in into.get((v.id, b), [])], 1, 1)
    for v in vehicles:
        add([(k, 1) for k in out.get((v.id, None), [])], 0, 1)
        for b in range(2 * n):
            add([(k, 1) for k in into.get((v.id, b), [])] + [(k, -1) for k in out.get((v.id, b), [])], 0)
        for i in range(n):                                         # the same vehicle picks it up and drops it
            add([(k, 1) for k in into.get((v.id, i), [])] + [(k, -1) for k in into.get((v.id, i + n), [])], 0, 0)
    for k, (v, a, b) in enumerate(arcs):
        size = (tasks[b % n].size or 0) * (1 if b < n else -1)
        takes = drives[k] + handling[v.id][b]
        if a is None:
            add([(S + b, 1), (k, -(v.free_at + takes - start))], start)
            add([(Q + b, 1), (k, -size)], 0)
        else:                                                      # free of it (big enough) when x is 0
            big = max(0.0, horizon + takes - soonest[b])
            add([(S + b, 1), (S + a, -1), (k, -big)], takes - big)
            add([(Q + b, 1), (Q + a, -1), (k, -2 * most)], size - 2 * most)
    for k in empties:
        add([(Q + arcs[k][1], 1), (k, most)], 0, most)
    for v in vehicles:
        for b in range(2 * n):                                     # its own capacity where it stops
            add([(Q + b, 1)] + [(k, most - v.capacity * (1 + 1e-9)) for k in into.get((v.id, b), [])], 0, most)
    for i, t in enumerate(tasks):
        add([(S + i + n, 1), (S + i, -1)], straight[i])
        add([(S + i + n, 1)] + [(k, start - opens[i] - handling[v.id][i + n]) for v in vehicles for k in into.get((v.id, i + n), [])], start)
        if t.due is not None:
            add([(L + i, 1), (S + i + n, -1)], -t.due)
    among = {}
    for k, (v, a, b) in enumerate(arcs):
        if a is not None:
            among.setdefault((min(a, b), max(a, b)), []).append(k)
    for both in among.values():                                    # nobody goes from one stop to another and back
        add([(k, 1) for k in both], 0, 1)
    wait, late = state.params["wait"], state.params["late"]
    columns = m + 5 * n
    lower = np.zeros(columns)
    lower[S:S + 2 * n] = soonest
    lower[Q:Q + n] = [t.size or 0 for t in tasks]
    upper = np.full(columns, np.inf)
    upper[:m] = 1
    upper[S:S + 2 * n] = horizon
    upper[Q:Q + 2 * n] = most
    for i, t in enumerate(tasks):
        if t.size is None:                                         # nothing else on board when it is picked up
            upper[Q + i] = 0
    result = milp(
        c=np.concatenate([drives, np.zeros(n), np.full(n, wait), np.zeros(2 * n), np.full(n, late)]),
        integrality=np.concatenate([np.ones(m), np.zeros(5 * n)]),
        bounds=Bounds(lower, upper),
        constraints=LinearConstraint(coo_matrix((values, (rows, cols)), shape=(len(low), columns)).tocsr(), low, high),
        options={"node_limit": int(state.params["nodes"]), "mip_rel_gap": 1e-7})        # nodes, never seconds: the plan must not depend on the machine
    if result.x is None:
        return None, None, None
    dual = result.mip_dual_bound if result.mip_dual_bound is not None else -np.inf
    return result.x[:m], result.fun - n * wait * now, dual - n * wait * now


if __name__ == "__main__":
    serve(milp_rounds, parameters={"loads": 6, "wait": 0.1, "late": 10.0, "nodes": 200000}, reads=["rounds"])
