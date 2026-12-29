"""How many machines and how much room: the cheapest line, found with SciPy (pip install scipy).

What it minimises is the cost of the machines and of the places less what is earned with each piece. Whole numbers are asked for as
such (``integrality``), and each generation is evaluated at once (``vectorized``): the runner is what runs in parallel."""
import os

from scipy.optimize import differential_evolution

import _path  # noqa: F401  (finds the module two folders up; yours needs none with simulean.py beside it)
import simulean

HERE = os.path.dirname(os.path.abspath(__file__))
PATHS = ["Cutting.capacity", "Welding.capacity", "Painting.capacity", "Welding Queue.capacity"]
METRICS = {"made": "Shipped.input"}


def cost(point, made):
    machines = point["Cutting.capacity"] + point["Welding.capacity"] + point["Painting.capacity"]
    return 300 * machines + 10 * point["Welding Queue.capacity"] - 12 * made


def main():
    with simulean.load(os.path.join(HERE, "flow_line.json")) as model:

        def objective(x):   # a column per candidate
            points = [dict(zip(PATHS, column)) for column in x.T]
            results = model.run_many(points, METRICS, replications=5)
            # nan (a point that failed) would stop the search: as bad as can be, instead
            return [cost(p, r["made"].mean) if r.ok else float("inf") for p, r in zip(points, results)]

        found = differential_evolution(objective, bounds=[(1, 5), (1, 6), (1, 4), (1, 20)], integrality=[True] * 4, vectorized=True,
                                       updating="deferred", popsize=6, maxiter=15, seed=1, polish=False)
        best = dict(zip(PATHS, map(int, found.x)))
        # the search saw always the same five seeds: others say whether it is as good as it seemed
        again = model.run(best, METRICS, replications=20, seed=1000)
        print("best:", best)
        print("cost: %.0f in the search, %.0f with other seeds; made %r" % (found.fun, cost(best, again["made"].mean), again["made"]))


if __name__ == "__main__":
    main()
