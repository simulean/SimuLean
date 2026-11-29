// Headless runner of the reference models: builds every model of
// SimuLean.Testing.ReferenceModels with the real HeadlessModelFactory / handlers, runs it twice
// (determinism) and compares the statistics with baselines/<model>.json.
//
//   dotnet run                      run all models and compare (exit code 1 on any failure)
//   dotnet run -- --update          (re)write the baselines from the current engine
//   dotnet run -- --model combiner  only that model (combinable with --update)
//   dotnet run -- --tolerance 1e-4  relative tolerance (default 1e-6)
//   dotnet run -- --on-demand       the full-size variants (ReferenceModels.OnDemand: no baseline) on seeds 1–3
//                                   (--seeds 1,2,3), their model KPIs and traffic counts; --model picks one
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SimuLean.Testing;

static class Program
{
    static int Main(string[] args)
    {
        bool update = args.Contains("--update");
        string only = Arg(args, "--model");
        double tol = double.TryParse(Arg(args, "--tolerance"), NumberStyles.Float, CultureInfo.InvariantCulture, out double t)
            ? t : ReferenceModelRunner.DefaultTolerance;
        if (args.Contains("--on-demand")) return OnDemand(only, Arg(args, "--seeds") ?? "1,2,3");
        string dir = Path.Combine(ProjectDir(), "baselines");
        Directory.CreateDirectory(dir);

        int failed = 0, passed = 0;
        foreach (var model in ReferenceModels.All())
        {
            if (only != null && model.Key != only) continue;
            string file = Path.Combine(dir, model.Key + ".json");
            try
            {
                var r1 = ReferenceModelRunner.Run(model.Key, model.Value);
                var r2 = ReferenceModelRunner.Run(model.Key, ReferenceModels.All().First(m => m.Key == model.Key).Value);
                var nondet = ReferenceModelRunner.Compare(ReferenceModelRunner.ToJson(r1), r2, 1e-9);   // JSON keeps 12 digits
                if (nondet.Count > 0)
                {
                    failed++;
                    Report(model.Key, "NOT DETERMINISTIC", nondet);
                    continue;
                }

                if (!update && !File.Exists(file))
                {
                    // never written silently: a deleted / renamed baseline or a new model must be committed on purpose
                    failed++;
                    Console.WriteLine($"  {model.Key,-22} FAIL no baseline {file} (run with --update and commit it)");
                    continue;
                }
                if (update)
                {
                    File.WriteAllText(file, ReferenceModelRunner.ToJson(r1) + "\n");
                    passed++;
                    Console.WriteLine($"  {model.Key,-22} baseline written ({Summary(r1)})");
                    continue;
                }

                var diffs = ReferenceModelRunner.Compare(File.ReadAllText(file), r1, tol);
                if (diffs.Count == 0) { passed++; Console.WriteLine($"  {model.Key,-22} ok   ({Summary(r1)})"); }
                else { failed++; Report(model.Key, "FAIL", diffs); }
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine($"  {model.Key,-22} ERROR {ex.GetType().Name}: {ex.Message}");
            }
        }
        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    // the full-size variants: run, never compared (reading only the model's KPIs and the traffic through RunResults)
    static int OnDemand(string only, string seeds)
    {
        if (only != null && !ReferenceModels.OnDemand().Any(m => m.Key == only))
        {
            Console.WriteLine($"  no on-demand model '{only}' (one of {string.Join(", ", ReferenceModels.OnDemand().Select(m => m.Key))})");
            return 1;
        }
        foreach (var model in ReferenceModels.OnDemand())
        {
            if (only != null && model.Key != only) continue;
            foreach (string s in seeds.Split(','))
            {
                var config = model.Value.Clone();
                config.Seed = int.Parse(s.Trim(), CultureInfo.InvariantCulture);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var clock = new SimuLean.SimClock(config.Seed);
                var factory = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
                factory.BuildModel(config);
                factory.StartModel();
                clock.AdvanceClock(config.MaxSimulationTime);
                var results = SimuLean.Results.RunResults.Capture(factory, model.Key);
                Console.WriteLine($"  {model.Key} seed {config.Seed} ({watch.Elapsed.TotalSeconds:F1} s)");
                foreach (var o in results.Objects.Where(o => o.Scope == SimuLean.Results.ResultScope.Model || o.Scope == SimuLean.Results.ResultScope.Traffic))
                    foreach (var kv in o.Metrics.Where(m => !m.Key.StartsWith("kpi:_", StringComparison.Ordinal)))
                        Console.WriteLine($"      {kv.Key} = {kv.Value.ToString("G6", CultureInfo.InvariantCulture)}");
                // the time shares of the moving teams (traffic waits, charging)
                foreach (var o in results.Of(SimuLean.Results.ResultScope.Team).Where(t => t.TryGet(SimuLean.Results.ResultMetrics.Distance, out double d) && d > 0))
                    foreach (var kv in o.Metrics.Where(m => SimuLean.Results.ResultMetrics.IsState(m.Key)))
                        Console.WriteLine($"      team:{o.Name}.{kv.Key} = {kv.Value.ToString("G4", CultureInfo.InvariantCulture)}");
            }
        }
        return 0;
    }

    static string Summary(ReferenceModelRunner.Result r)
    {
        var sinks = r.Stats.Where(s => s.Value.GetValueOrDefault("output") == 0 && s.Value.GetValueOrDefault("input") > 0)
                           .Select(s => $"{s.Key}={s.Value["input"]}");
        return $"{r.Elements} elements, {r.Connections} connections; in end elements: {string.Join(" ", sinks)}";
    }

    static void Report(string model, string what, List<string> diffs)
    {
        Console.WriteLine($"  {model,-22} {what}");
        foreach (var d in diffs.Take(20)) Console.WriteLine("      " + d);
        if (diffs.Count > 20) Console.WriteLine($"      … {diffs.Count - 20} more");
    }

    static string Arg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    // The project folder (baselines live next to the sources, not in bin/).
    static string ProjectDir()
    {
        string d = AppContext.BaseDirectory;
        while (d != null && !File.Exists(Path.Combine(d, "referencemodels.csproj"))) d = Path.GetDirectoryName(d);
        return d ?? Directory.GetCurrentDirectory();
    }
}
