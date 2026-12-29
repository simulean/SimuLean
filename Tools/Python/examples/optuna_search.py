"""Two objectives at once with Optuna (pip install optuna): fewer machines, and less time for each piece.

Optuna is asked for a batch of candidates and told what they gave (*ask and tell*), so that the runner simulates them in parallel."""
import os

import optuna

import _path  # noqa: F401  (finds the module two folders up; yours needs none with simulean.py beside it)
import simulean

HERE = os.path.dirname(os.path.abspath(__file__))
RANGES = {"Cutting.capacity": (1, 5), "Welding.capacity": (1, 6), "Painting.capacity": (1, 4), "Welding Queue.capacity": (1, 20)}
METRICS = {"made": "Shipped.input", "lead": "Shipped.tis_avg"}


def machines(point):
    return sum(n for path, n in point.items() if "Queue" not in path)


def main(batches=12, batch=16):
    optuna.logging.set_verbosity(optuna.logging.WARNING)
    study = optuna.create_study(directions=["minimize", "minimize"], sampler=optuna.samplers.NSGAIISampler(population_size=batch, seed=1))
    with simulean.load(os.path.join(HERE, "flow_line.json")) as model:
        results = {}
        for _ in range(batches):
            trials = [study.ask() for _ in range(batch)]
            points = [{path: t.suggest_int(path, *limits) for path, limits in RANGES.items()} for t in trials]
            for t, r in zip(trials, model.run_many(points, METRICS, replications=5)):
                results[t.number] = r
                if r.ok:
                    study.tell(t, [machines(r.values), r["lead"].mean])
                else:
                    study.tell(t, state=optuna.trial.TrialState.FAIL)
        front = {tuple(t.params.items()): results[t.number] for t in study.best_trials}
        for r in sorted(front.values(), key=lambda r: machines(r.values)):
            print(machines(r.values), "machines: lead", r["lead"], "made", r["made"], r.values)
        # to compare them in the editor: SimuLean window > Results > Open...
        # model.save("front.json", front.values())


if __name__ == "__main__":
    main()
