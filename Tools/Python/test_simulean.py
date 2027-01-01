"""The module against a runner: python Tools/Python/test_simulean.py [runner] (without it, the one it finds)."""
import gc
import io
import json
import math
import os
import pickle
import shutil
import subprocess
import sys
import tempfile
import threading
import time
import unittest
import warnings

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import simulean

LINE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "examples", "flow_line.json")
MADE = {"made": "Shipped.input"}
RUNNER = None


def _runs(pid):
    if os.name == "nt":
        return str(pid) in subprocess.run(["tasklist", "/FI", "PID eq %d" % pid, "/NH"], stdout=subprocess.PIPE).stdout.decode(errors="replace")
    try:
        os.kill(pid, 0)
    except OSError:
        return False
    with open("/proc/%d/stat" % pid) if os.path.isdir("/proc") else io.StringIO(") S") as f:
        return f.read().rsplit(")", 1)[1].split()[0] != "Z"   # ended, and nobody has asked for its code yet


def _made_elsewhere(args):   # in another process
    model, n = args
    return model.run({"Cutting.capacity": n}, MADE)["made"].mean


class TheModule(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.model = simulean.load(LINE, runner=RUNNER)

    @classmethod
    def tearDownClass(cls):
        cls.model.close()

    def test_a_point_has_a_value_per_replication_and_its_interval(self):
        r = self.model.run({"Cutting.capacity": 2}, MADE, replications=5, seed=3)
        made = r["made"]
        self.assertEqual((r.status, r.seeds, made.n, len(made.values)), ("ok", [3, 4, 5, 6, 7], 5, 5))
        self.assertAlmostEqual(made.mean, sum(made.values) / 5)
        self.assertAlmostEqual(made.half_width, 2.77645 * made.sem, places=3)

    def test_the_same_seeds_give_the_same_numbers_alone_or_among_others(self):
        points = [{"Cutting.capacity": n, "Welding.capacity": m} for n in (1, 2) for m in (2, 3)]
        together = self.model.run_many(points, MADE, replications=3)
        self.assertEqual([r.values for r in together], points)
        for p, r in zip(points, together):
            self.assertEqual(self.model.run(p, MADE, replications=3)["made"].values, r["made"].values)

    def test_a_bad_point_does_not_lose_the_others(self):
        good, bad, last = self.model.run_many([{"Cutting.capacity": 2}, {"Cutting.capacity": 2.5}, {"Cutting.capacity": 3.0}], MADE)
        self.assertEqual((good.status, bad.status, last.status), ("ok", "failed", "ok"))
        self.assertIn("whole numbers", bad.error)
        self.assertTrue(math.isnan(bad["made"].mean))
        with self.assertRaises(simulean.RunFailed) as raised:
            self.model.run({"Cutting.capacity": 2.5}, MADE)
        self.assertEqual(raised.exception.result.status, "failed")

    def test_a_distribution_changes_its_type_and_its_numbers_together(self):
        d = "Cutting.delayStrategy."
        constant, uniform, short, own = self.model.run_many(
            [{d + "strategyType": "Constant", d + "constantValue": 8}, {d + "uniformMin": 4, d + "uniformMax": 12, d + "strategyType": "Uniform"},
             {d + "strategyType": "Constant"}, {}], MADE)
        self.assertEqual([r.status for r in (constant, uniform, short, own)], ["ok", "ok", "failed", "ok"])
        self.assertIn("constantValue", short.error)
        with self.assertRaises(simulean.RequestRefused):   # nobody says that it is a Constant
            self.model.run({d + "constantValue": 8}, MADE)

    def test_an_unknown_name_is_refused_with_the_closest(self):
        for values, metrics in ({"Cuting.capacity": 2}, MADE), ({}, {"made": "Shiped.input"}):
            with self.assertRaisesRegex(simulean.RequestRefused, "Did you mean"):
                self.model.run(values, metrics)

    def test_a_mean_without_one_of_its_replications_is_no_mean(self):
        m = simulean.Metric([1.0, math.nan, 3.0], 2.0)
        self.assertTrue(math.isnan(m.mean) and math.isnan(m.half_width))
        self.assertEqual(m.n, 2)

    def test_out_of_time_says_so_and_the_model_goes_on(self):
        with self.assertRaises(simulean.RunFailed) as raised:
            self.model.run({}, MADE, replications=20000, timeout=0.3)
        self.assertEqual(raised.exception.result.status, "timeout")
        self.assertEqual(self.model.run({}, MADE).status, "ok")

    def test_what_can_be_set_and_read(self):
        capacity, = self.model.parameters("cutting.capacity")
        self.assertEqual((capacity["kind"], capacity["value"]), ("integer", 2))
        self.assertIn("Shipped.tis_avg", [m["path"] for m in self.model.metrics("shipped")])

    def test_metrics_by_their_paths_alone(self):
        r = self.model.run({}, ["Shipped.input", "Cutting Queue.stay_avg"])
        self.assertEqual(list(r.metrics), ["Shipped.input", "Cutting Queue.stay_avg"])

    def test_the_saved_results_are_the_same_numbers(self):
        rs = self.model.run_many([{"Cutting.capacity": n} for n in (1, 2)], MADE, replications=2)
        with tempfile.TemporaryDirectory() as folder:
            path = self.model.save(os.path.join(folder, "naïve é.json"), rs, names=["one", "two"])
            with open(path, encoding="utf-8") as f:
                saved = json.load(f)["tables"]["metrics"]
        self.assertEqual([r["scenario"] for r in saved], ["one", "one", "two", "two"])
        self.assertEqual([r["value"] for r in saved], rs[0]["made"].values + rs[1]["made"].values)
        with self.assertRaises(ValueError):
            self.model.save("x.json", [rs[0], self.model.run({}, MADE)])

    def test_shared_by_threads(self):
        got = {}
        threads = [threading.Thread(target=lambda n=n: got.update({n: self.model.run({"Cutting.capacity": n}, MADE)["made"].mean})) for n in (1, 2, 3)]
        [t.start() for t in threads]
        [t.join() for t in threads]
        self.assertEqual(got, {n: self.model.run({"Cutting.capacity": n}, MADE)["made"].mean for n in (1, 2, 3)})

    def test_sent_to_another_process(self):
        import multiprocessing
        model = pickle.loads(pickle.dumps(self.model))
        with multiprocessing.get_context("spawn").Pool(1) as pool:
            made = pool.map(_made_elsewhere, [(model, 1), (model, 2)])
        self.assertEqual(made, [self.model.run({"Cutting.capacity": n}, MADE)["made"].mean for n in (1, 2)])

    def test_a_pool_uses_one_runner_per_process(self):
        sent = pickle.dumps(self.model)
        self.assertIs(pickle.loads(sent), pickle.loads(sent))

    def test_a_dropped_model_takes_its_runner_with_it(self):
        model = simulean.load(LINE, runner=RUNNER)
        process = model._session.process
        del model
        gc.collect()
        self.assertIsNotNone(process.wait(10))

    def test_the_runner_ends_when_its_program_is_killed(self):
        code = ("import sys, simulean; m = simulean.load(%r, runner=%r); print(m._session.process.pid, flush=True); "
                "m.run({}, ['Shipped.input'], horizon=3e8)" % (LINE, simulean.find_runner(RUNNER, LINE)))
        parent = subprocess.Popen([sys.executable, "-c", code], stdout=subprocess.PIPE, cwd=os.path.dirname(os.path.abspath(simulean.__file__)))
        runner = int(parent.stdout.readline())
        time.sleep(1)   # into the run
        parent.kill()
        parent.wait()
        parent.stdout.close()
        end = time.monotonic() + 15
        while _runs(runner) and time.monotonic() < end:
            time.sleep(0.2)
        self.assertFalse(_runs(runner))

    def test_what_was_answered_before_the_runner_died_is_kept(self):
        with simulean.load(LINE, runner=RUNNER, threads=2) as model:
            points = [{"Cutting.capacity": 1 + i % 4} for i in range(256)] + [{}] * 20000
            for wait in 1, 5, 20:   # a busy computer may answer nothing in the first
                model.open()
                killer = threading.Timer(wait, model._session.process.kill)
                killer.start()
                results = model.run_many(points, MADE)
                if results[0].ok:
                    break
            self.assertEqual((results[0].status, results[-1].status), ("ok", "failed"))
            self.assertIn("ended", results[-1].error)
            self.assertEqual(model.run({}, MADE).status, "ok")

    def test_a_point_done_before_the_time_was_out_has_its_interval(self):
        for timeout in 1, 5, 20:   # a busy computer may finish none in the first
            results = self.model.run_many([{}] * 10000, MADE, replications=5, timeout=timeout)
            done = [r for r in results if r.ok]
            if done:
                break
        self.assertTrue(done and len(done) < len(results))
        self.assertFalse(math.isnan(done[0]["made"].half_width))

    def test_a_model_file_that_changes_is_not_mixed_with_the_one_loaded(self):
        with tempfile.TemporaryDirectory() as folder:
            path = os.path.join(folder, "m.json")
            shutil.copy(LINE, path)
            with simulean.load(path, runner=RUNNER) as model:
                model.close()
                with open(path, "a") as f:
                    f.write("\n")
                with self.assertRaisesRegex(simulean.SimuLeanError, "has changed"):
                    model.run({}, MADE)

    def test_what_cannot_be_asked_is_refused(self):
        for asked in {"seed": 2 ** 31}, {"seed": 2 ** 31 - 1, "replications": 2}, {"horizon": 0}, {"warmup": -1}, {"replications": 0}:
            with self.assertRaises(ValueError):
                self.model.run({}, MADE, **asked)

    def test_metric_names_that_look_alike_stay_apart(self):
        self.assertEqual(len(set(simulean._identifiers(["x_y", "x_y_2", "x y", "x.y", "2", ""]))), 6)

    def test_a_model_of_another_version_is_told(self):
        with open(LINE, encoding="utf-8") as f:
            text = json.load(f)
        with tempfile.TemporaryDirectory() as folder:
            path = os.path.join(folder, "other.json")
            with open(path, "w", encoding="utf-8") as f:
                json.dump(dict(text, engine="another", simulean="1.0.0"), f)
            with warnings.catch_warnings(record=True) as told:
                warnings.simplefilter("always")
                simulean.load(path, runner=RUNNER).close()
            self.assertTrue(any("SimuLean 1.0.0, engine another" in str(w.message) for w in told))
            with self.assertRaises(simulean.RequestRefused):
                simulean.load(path, runner=RUNNER, strict=True)

    def test_the_runner_of_a_project_is_the_one_of_the_version_that_wrote_the_model(self):
        name = "simulean.exe" if os.name == "nt" else "simulean"
        system = {"win32": "win-x64", "darwin": "osx-arm64"}.get(sys.platform, "linux-x64")
        with tempfile.TemporaryDirectory() as project:
            def put(*folders):
                folder = os.path.join(project, *folders)
                os.makedirs(folder)
                open(os.path.join(folder, name), "w").close()
                return os.path.join(folder, name)
            model = os.path.join(project, "studies", "m.json")
            os.makedirs(os.path.dirname(model))
            with open(model, "w") as f:
                f.write('{"engine": "aaa"}')
            last = put("Library", "SimuLeanRunner", "bbb-2")
            self.assertEqual(simulean.find_runner(None, model), last)
            released = put("SimuLeanRunner", system)
            self.assertEqual(simulean.find_runner(None, model), released)
            own = put("Library", "SimuLeanRunner", "aaa-1")
            self.assertEqual(simulean.find_runner(None, model), own)
            self.assertEqual(simulean.find_runner(project, model), own)

    def test_no_runner_says_where_it_looked(self):
        with self.assertRaisesRegex(simulean.RunnerNotFound, "nowhere"):
            simulean.find_runner("nowhere/simulean")


if __name__ == "__main__":
    if len(sys.argv) > 1 and not sys.argv[1].startswith("-"):
        RUNNER = os.path.abspath(sys.argv.pop(1))
    unittest.main()
