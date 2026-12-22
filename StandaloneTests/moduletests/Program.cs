// An optional engine module registers with no core edit: the example module of this suite (PulseExample, an assembly the
// core does not reference) is found by discovery, its element builds, runs headless and reports its statistic through
// the results, the vocabulary and the parameter catalog; a clash between modules or with the core fails naming them. Then
// the conformance suite runs whole with the module loaded, so a module's types meet the same checks as the core's.
// Run: dotnet run  (from StandaloneTests/moduletests)
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using PulseExample;
using SimuLean;
using SimuLean.Optimization;
using SimuLean.Results;
using SimuLean.Serialization;
using SimuLean.Testing;

static class ModuleProgram
{
    static int passed, failed;

    static void Check(bool cond, string what)
    {
        if (cond) passed++;
        else { failed++; Console.WriteLine("  FAIL: " + what); }
    }

    static int Main(string[] args)
    {
        Run("Discovery: the module, its element type, settings class and handler are found with no core edit", TestDiscovery);
        Run("Build and run: the module's element builds from its config, runs headless and reports its statistic; the line's results are unchanged", TestRun);
        Run("Configuration: the module's settings survive the JSON round trip; its parameters are in the catalog", TestConfig);
        Run("Vocabulary: the module's statistic is declared under its own group", TestVocabulary);
        Run("Validation: a type declared twice, a handler without settings or settings without a handler fail naming the module", TestValidation);
        Console.WriteLine($"\n{passed} passed, {failed} failed");

        Console.WriteLine("\n== conformance with the module loaded");
        var conformance = typeof(ModuleProgram).Assembly.GetType("Program").GetMethod("Main", BindingFlags.NonPublic | BindingFlags.Static);
        int code = (int)conformance.Invoke(null, new object[] { args });
        return failed == 0 && code == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception ex) { failed++; Console.WriteLine("  EXCEPTION: " + ex); }
    }

    static void TestDiscovery()
    {
        Check(EngineModules.All.Any(m => m is PulseModule), "the module is found");
        Check(ElementSettings.TypeFor("Pulse") == typeof(PulseSettings), "its settings class is the type's");
        Check(ElementSettings.TypeNames.Contains("Pulse") && ElementSettings.TypeNames.Contains("Sink"), "the type names hold the core's and the module's");
        Check(ElementHandlerRegistry.CreateDefault().TryGetHandler("Pulse", out var h) && h is PulseHandler, "the default registry has its handler");
        Check(new ElementConfig("p", "Pulse", "p").Settings is PulseSettings, "a config of the type gets its settings");
        Check(ReferenceModels.All().Any(kv => kv.Key == PulseModule.ModelName), "its reference model is among the reference models");
    }

    static RunResults RunModel(SimulationConfig model)
    {
        var set = new Study(model) { Threads = 1 }.Run();
        var run = set.Runs.First();
        if (run.Error != null) throw new InvalidOperationException(run.Error);
        return run.Results;
    }

    static void TestRun()
    {
        var with = RunModel(PulseModule.Model());
        var pulse = with.Find(ResultScope.Element, "pulse");
        double n = double.NaN;
        Check(pulse != null && pulse.TryGet(Pulse.Pulses, out n) && n == 2 * Math.Floor(1999.0 / 7), $"pulses = 2 × the ticks before 2000 (got {n})");
        var without = RunModel(ReferenceModels.BasicLine());
        foreach (string id in new[] { "src", "q", "srv", "sink" })
        {
            var a = with.Find(ResultScope.Element, id);
            var b = without.Find(ResultScope.Element, id);
            Check(a != null && b != null && a.Metrics.Count == b.Metrics.Count && a.Metrics.All(kv => b.TryGet(kv.Key, out double x) && x.Equals(kv.Value)),
                  $"{id}: the same results with the module's element in the model");
        }
    }

    static void TestConfig()
    {
        var model = PulseModule.Model();
        var back = ConfigJson.Deserialize(ConfigJson.Serialize(model));
        var p = back.Elements.Single(e => e.Type == "Pulse").SettingsAs<PulseSettings>();
        Check(p != null && p.Period == 7 && p.Weight == 2, "the settings survive the JSON round trip");
        var keys = ModelParameterCatalog.ForElement(model.Elements.Single(e => e.Type == "Pulse")).Select(x => x.Key).ToList();
        Check(keys.Contains("period") && keys.Contains("weight"), "the catalog has its parameters: " + string.Join(", ", keys));
        Check(ParameterSchema.Undecided(typeof(PulseSettings)).Count == 0, "every setting decided");
    }

    static void TestVocabulary()
    {
        Check(Vocabulary.DeclaredStatistics().Contains(Pulse.Pulses), "declared");
        var s = Vocabulary.Statistics();
        Check(s.TryGetValue("module:Pulse", out var g) && ((IEnumerable<string>)g).Contains(Pulse.Pulses), "under module:Pulse");
    }

    sealed class Module : EngineModule
    {
        readonly string name; readonly string[] handlers; readonly (string, Type)[] settings;
        public Module(string name, string[] handlers, params (string, Type)[] settings) { this.name = name; this.handlers = handlers; this.settings = settings; }
        public override string Name => name;
        public override IEnumerable<IElementHandler> Handlers() => handlers.Select(t => (IElementHandler)new Named(t));
        public override IEnumerable<KeyValuePair<string, Type>> SettingsTypes() => settings.Select(x => new KeyValuePair<string, Type>(x.Item1, x.Item2));
    }

    sealed class Named : ElementHandlerBase
    {
        readonly string type;
        public Named(string type) { this.type = type; }
        public override string TypeName => type;
        public override Element Build(ElementConfig config, SimClock clock, IVElement vElement) => null;
    }

    static void Fails(string what, string expected, params EngineModule[] modules)
    {
        string msg = null;
        try { EngineModules.Validate(modules); } catch (InvalidOperationException e) { msg = e.Message; }
        Check(msg != null && msg.Contains(expected), $"{what}: '{expected}' expected, got '{msg ?? "no error"}'");
    }

    static void TestValidation()
    {
        var ok = EngineModules.Validate(new EngineModule[] { new Module("A", new[] { "X" }, ("X", typeof(PulseSettings))) });
        Check(ok.Count == 1 && ok["X"] == typeof(PulseSettings), "a valid module");
        Fails("a core type", "already declared by the core", new Module("A", new[] { "Sink" }, ("Sink", typeof(PulseSettings))));
        Fails("two modules", "already declared by module 'A'",
              new Module("A", new[] { "X" }, ("X", typeof(PulseSettings))), new Module("B", new[] { "X" }, ("X", typeof(PulseSettings))));
        Fails("no handler", "declares settings for 'X' but no handler", new Module("A", new string[0], ("X", typeof(PulseSettings))));
        Fails("no settings", "has a handler for 'X' but declares no settings", new Module("A", new[] { "X" }));
        Fails("a handler of a core type", "the type is the core's", new Module("A", new[] { "Sink" }));
        Fails("one name, two modules", "is empty or another module's", new Module("A", new string[0]), new Module("A", new string[0]));
        Fails("a type twice in one module", "declares the element type 'X' twice", new Module("A", new[] { "X" }, ("X", typeof(PulseSettings)), ("X", typeof(PulseSettings))));
        Fails("two handlers of one type", "has two handlers for 'X'", new Module("A", new[] { "X", "X" }, ("X", typeof(PulseSettings))));
        Fails("not settings", "must be a concrete ElementSettings", new Module("A", new[] { "X" }, ("X", typeof(string))));
    }
}
