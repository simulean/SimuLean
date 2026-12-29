"""A planner to start from: who does which task, decided in one function.

It gives each waiting task to the free vehicle that reaches it first, and a task that has waited long goes before a near
one. Change ``my_planner`` for a method of your own: a heuristic, or a model for a solver (in the SimuLean project,
Tools/Planner/examples/milp_order.py).

Register this file in SimuLean: window SimuLean > Settings > Planners.
"""

from simulean_planner import serve


def my_planner(state):
    # state.members: who there is       m.id, m.free, m.free_at (when it will be), m.free_place
    # state.tasks:   what waits         t.id, t.pickup, t.drop, t.asked_at, t.eligible (who may do it)
    # state.empty_time(m, t), state.duration(m, t): expected times; None when they are not known
    # state.params:  the parameters declared below, with the values of the model
    pairs = []
    for m in state.members:
        for t in state.tasks:
            if m.free and m.id in t.eligible:
                waited = state.now - t.asked_at
                pairs.append((state.empty_time(m, t, unknown=1e9) - state.params["weight"] * waited, m.id, t.id))
    plan, given = {}, set()
    for cost, member, task in sorted(pairs):
        if member not in plan and task not in given:
            plan[member] = [task]                                  # more than one task: in the order it will do them
            given.add(task)
    return plan                                                    # a task that is not named waits for the next plan


if __name__ == "__main__":
    serve(my_planner, parameters={"weight": 0.5})
