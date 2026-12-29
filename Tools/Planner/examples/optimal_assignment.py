"""The team's own batch written in Python: the free vehicles and as many of the first waiting tasks, matched at the least
total distance (the Hungarian method). It gives the same run as the batch without a planner, so it is the measure of any
other: what beats this one beats what SimuLean does by itself."""

import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
from simulean_planner import Plan, serve


def assign(cost):
    """The column of each row at the least total cost (math.inf: not allowed; -1: none)."""
    rows, cols = len(cost), len(cost[0]) if cost else 0
    if not rows or not cols:
        return [-1] * rows
    turned = rows > cols                                           # the shorter side is assigned
    c = [list(column) for column in zip(*cost)] if turned else cost
    n, m = len(c), len(c[0])
    big = (max((abs(v) for row in c for v in row if v < math.inf), default=0) + 1) * (2.0 * n + 2)
    u, v, p, way = [0.0] * (n + 1), [0.0] * (m + 1), [0] * (m + 1), [0] * (m + 1)
    for i in range(1, n + 1):
        p[0], j0 = i, 0
        least, used = [math.inf] * (m + 1), [False] * (m + 1)
        while True:
            used[j0] = True
            i0, delta, j1 = p[j0], math.inf, 0
            for j in range(1, m + 1):
                if used[j]:
                    continue
                x = c[i0 - 1][j - 1]
                reduced = (x if x < math.inf else big) - u[i0] - v[j]
                if reduced < least[j]:
                    least[j], way[j] = reduced, j0
                if least[j] < delta:
                    delta, j1 = least[j], j
            for j in range(m + 1):
                if used[j]:
                    u[p[j]] += delta
                    v[j] -= delta
                else:
                    least[j] -= delta
            j0 = j1
            if p[j0] == 0:
                break
        while j0:
            j1 = way[j0]
            p[j0] = p[j1]
            j0 = j1
    result = [-1] * rows
    for j in range(1, m + 1):
        if p[j]:
            row, col = (j - 1, p[j] - 1) if turned else (p[j] - 1, j - 1)
            if cost[row][col] < math.inf:
                result[row] = col
    return result


def optimal_assignment(state):
    plan, free, tasks = {}, [m for m in state.members if m.free], list(state.tasks)
    # again with who is left, while somebody gets something: a task nobody left may do does not keep a vehicle idle
    while free:
        rows = [t for t in tasks if any(m.id in t.eligible for m in free)][:len(free)]
        cost = [[state.distance(m, t, unknown=math.inf) if m.id in t.eligible else math.inf for m in free] for t in rows]
        pairs = [(t, free[k]) for t, k in zip(rows, assign(cost)) if k >= 0]
        if not pairs:
            break
        for t, m in pairs:
            plan[m.id] = [t.id]
            tasks.remove(t)
            free.remove(m)
    return Plan(plan, status="Optimal")


if __name__ == "__main__":
    serve(optimal_assignment)
