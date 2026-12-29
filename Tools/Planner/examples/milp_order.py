"""A MILP that decides who does each task and in which order, solved with HiGHS (``pip install scipy``).

It counts on the vehicles that are about to be free, so it can keep a task for one of them instead of sending another from
far away. Any other solver takes the same place: only ``solve`` knows about this one.

    x[v, i, j] = 1   vehicle v does task j right after i (i = 0: it is the first of v)
    s[j]             when the loading of task j starts

    minimise    sum of s[j] - since[j]                                     the total wait until loading
                + small * the empty travel                                 among equals, the least travel
    subject to  sum over v, i of x[v, i, j] = 1                            every task is done once
                sum over i of x[v, i, j] >= sum over k of x[v, j, k]       v leaves task j only if it did it
                sum over j of x[v, 0, j] <= 1                              one first task per vehicle
                s[j] >= free_at[v] + empty(v, j)            if x[v, 0, j]
                s[j] >= s[i] + duration(v, i) + empty(i, j) if x[v, i, j]
                s[j] >= ready_at[j]                         for work that is announced (milp_ahead.py)

since[j] is when j was asked for, or is expected to be ready.
"""

import os
import sys

import numpy as np
from scipy.optimize import Bounds, LinearConstraint, milp
from scipy.sparse import coo_matrix

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
from simulean_planner import NO_PLAN, Plan, serve


def milp_order(state):
    vehicles = [v for v in state.members if v.free_at is not None]
    tasks = []
    for t in state.tasks + state.announced:                        # the first ones, in the team's order: the size is bounded
        if any(v.id in t.eligible and state.empty_time(v, t) is not None for v in vehicles):
            tasks.append(t)
        if len(tasks) == state.params["tasks"]:
            break
    if not tasks:
        return NO_PLAN
    arcs, travel, lasts = [], [], []                               # (v, i, j), its empty travel, the duration of i
    for v in vehicles:
        able = [t for t in tasks if v.id in t.eligible]
        for j in able:
            for i in [None] + [t for t in able if t is not j]:
                empty = state.empty_time(v, j, start=i) if i else state.empty_time(v, j)
                last = state.duration(v, i) if i else 0.0
                if empty is not None and last is not None:         # what is not known is not planned after
                    arcs.append((v, i, j))
                    travel.append(empty)
                    lasts.append(last)
    x, plan_value, bound = solve(state, vehicles, tasks, arcs, travel, lasts)
    if x is None:
        return NO_PLAN
    after = {(v.id, i and i.id): j.id for (v, i, j), one in zip(arcs, x) if one > 0.5}
    plan = {}
    for v in vehicles:
        at = after.get((v.id, None))
        while at:
            plan.setdefault(v.id, []).append(at)
            at = after.get((v.id, at))
    return Plan(plan, status="Optimal" if plan_value - bound <= 1e-6 * max(1, abs(plan_value)) else "Feasible", objective=plan_value, bound=bound)


def solve(state, vehicles, tasks, arcs, travel, lasts):
    n, m = len(arcs), len(tasks)
    column = {t.id: n + k for k, t in enumerate(tasks)}            # s[j]
    earliest = min(v.free_at for v in vehicles)
    ready = [max(earliest, t.ready_at or earliest) for t in tasks]
    late = max([v.free_at for v in vehicles] + ready) + sum(travel) + sum(lasts)
    rows, cols, values, low, high = [], [], [], [], []

    def add(terms, lo, hi):
        for c, a in terms:
            rows.append(len(low))
            cols.append(c)
            values.append(a)
        low.append(lo)
        high.append(hi)

    for t in tasks:
        add([(k, 1) for k, (v, i, j) in enumerate(arcs) if j is t], 1, 1)
    for v in vehicles:
        add([(k, 1) for k, (w, i, j) in enumerate(arcs) if w is v and i is None], 0, 1)
        for t in tasks:
            into = [(k, 1) for k, (w, i, j) in enumerate(arcs) if w is v and j is t]
            out = [(k, -1) for k, (w, i, j) in enumerate(arcs) if w is v and i is t]
            if out:
                add(into + out, 0, np.inf)
    for k, (v, i, j) in enumerate(arcs):
        s = column[j.id]
        if i is None:
            add([(s, 1), (k, -(v.free_at + travel[k] - earliest))], earliest, np.inf)
        else:                                                      # free of it (big enough) when x is 0
            big = late - earliest + lasts[k] + travel[k]
            add([(s, 1), (column[i.id], -1), (k, -big)], lasts[k] + travel[k] - big, np.inf)
    small = 1e-4
    result = milp(
        c=np.concatenate([small * np.array(travel), np.ones(m)]),
        integrality=np.concatenate([np.ones(n), np.zeros(m)]),
        bounds=Bounds(np.concatenate([np.zeros(n), ready]), np.concatenate([np.ones(n), np.full(m, late)])),
        constraints=LinearConstraint(coo_matrix((values, (rows, cols)), shape=(len(low), n + m)).tocsr(), low, high),
        options={"node_limit": int(state.params["nodes"])})        # nodes, never seconds: the plan must not depend on the machine
    if result.x is None:
        return None, None, None
    asked = sum(t.asked_at if t.ready_at is None else t.ready_at for t in tasks)
    dual = result.mip_dual_bound if result.mip_dual_bound is not None else -np.inf
    return result.x[:n], result.fun - asked, dual - asked


if __name__ == "__main__":
    serve(milp_order, parameters={"tasks": 6, "nodes": 2000})
