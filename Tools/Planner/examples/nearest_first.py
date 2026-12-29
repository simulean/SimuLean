"""The shortest planner: each waiting task, in the team's order, to the free vehicle that reaches it first."""

import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
from simulean_planner import serve


def nearest_first(state):
    plan, free = {}, [m for m in state.members if m.free]
    for task in state.tasks:
        able = [m for m in free if m.id in task.eligible]
        if able:
            best = min(able, key=lambda m: state.empty_time(m, task, unknown=math.inf))
            plan[best.id] = [task.id]
            free.remove(best)
    return plan


if __name__ == "__main__":
    serve(nearest_first)
