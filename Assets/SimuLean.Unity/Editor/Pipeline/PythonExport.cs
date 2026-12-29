using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimuLean.Data;
using SimuLean.Optimization;
using SimuLean.Serialization;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The model of the scene for a program in Python (<c>Tools/Python</c>): the model file, the module that evaluates it and, the
    /// first time, a script that works, with a parameter and a metric of that model, to start from.
    /// </summary>
    internal static class PythonExport
    {
        internal const string Module = "simulean.py";

        /// <summary>Writes them beside each other. The script and the module are the user's once written: a script there is kept as it
        /// is, and the module is only brought up to date. Returns the script.</summary>
        internal static string Write(SimulationConfig config, string file, string projectRoot)
        {
            string module = Path.Combine(projectRoot, "Tools", "Python", Module);
            if (!File.Exists(module)) throw new IOException($"The Python module is not in this project: its folder {Path.Combine("Tools", "Python")} is missing.");
            // a path from the project's folder says nothing to a program that runs from another
            foreach (var e in config.Elements)
                if (e.TryGet("tableDatabase", out object d) && d is string database && database.Length > 0) e.Set("tableDatabase", Path.GetFullPath(Path.Combine(projectRoot, database)));
            string folder = Path.GetDirectoryName(Path.GetFullPath(file)), script = Path.Combine(folder, Path.GetFileNameWithoutExtension(file) + "_study.py");
            File.WriteAllText(file, ModelText(config, ExternalRunner.Fingerprint(projectRoot)));
            string beside = Path.Combine(folder, Module);
            if (Path.GetFullPath(module) != beside) File.Copy(module, beside, true);
            if (!File.Exists(script)) File.WriteAllText(script, Script(config, Path.GetFileName(file), Outside(folder, projectRoot) ? projectRoot.Replace('\\', '/') : null));
            return script;
        }

        // the module looks for the runner in the project its files are in; elsewhere the script has to say where it is
        private static bool Outside(string folder, string projectRoot)
            => !(folder + Path.DirectorySeparatorChar).StartsWith(Path.GetFullPath(projectRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, System.StringComparison.OrdinalIgnoreCase);

        /// <summary>The model file with the engine that wrote it: a rule changed since would otherwise give other results in a runner
        /// built before, and nothing would tell.</summary>
        internal static string ModelText(SimulationConfig config, string engine)
        {
            string text = ConfigJson.Serialize(config);
            return "{\"engine\":" + MiniJson.Serialize(engine) + "," + text.Substring(1);
        }

        /// <summary>A script that compares a few values of a parameter of the model and saves them for the Results tab.</summary>
        internal static string Script(SimulationConfig config, string modelFile, string project)
        {
            var (path, values) = ParameterOf(config);
            string metric = config.Elements.Where(e => e.Type == "Sink").Select(e => e.Name + ".input").FirstOrDefault() ?? "model.end_time";
            string Py(string text) => MiniJson.Serialize(text);
            string points = path == null ? "[{}]   # {path: value}; model.parameters() lists the paths" : "[{" + Py(path) + ": n} for n in [" + string.Join(", ", values) + "]]";
            return string.Join("\n", new[]
            {
                "\"\"\"Evaluates the model from Python. Run it with: python " + Path.GetFileNameWithoutExtension(modelFile) + "_study.py\"\"\"",
                "import os",
                "",
                "import simulean",
                "",
                "HERE = os.path.dirname(os.path.abspath(__file__))",
                project == null ? null : "PROJECT = " + Py(project) + "   # the Unity project, which keeps the program that simulates",
                "",
                "with simulean.load(os.path.join(HERE, " + Py(modelFile) + ")" + (project == null ? "" : ", runner=PROJECT") + ") as model:",
                "    # what can be set and what can be read, by part of the path",
                "    # for p in model.parameters(\"\"): print(p[\"path\"], p[\"value\"])",
                "    # for m in model.metrics(\"\"): print(m[\"path\"], m[\"value\"])",
                "",
                "    points = " + points,
                "    results = model.run_many(points, metrics={\"result\": " + Py(metric) + "}, replications=5)",
                "    for r in results:",
                "        print(r.values, r.status, r[\"result\"])",
                "",
                "    # SimuLean window > Results > Open...",
                "    model.save(os.path.join(HERE, " + Py(Path.GetFileNameWithoutExtension(modelFile) + "_results.json") + "), [r for r in results if r.status != \"failed\"])",
                "",
            }.Where(l => l != null));
        }

        // a number of servers, places or people: what a first question is usually about
        private static (string path, List<int> values) ParameterOf(SimulationConfig config)
        {
            var found = config.ResourceTeams.Select(t => ("team:" + t.Name + ".", ModelParameterCatalog.For(config, ParameterScope.Team, t.Name), ModelParameterCatalog.TeamMembers))
                .Concat(config.Elements.OrderBy(e => e.Type == "MultiServer" ? 0 : 1).Select(e => (e.Name + ".", ModelParameterCatalog.For(config, ParameterScope.Element, e.Name), "capacity")));
            foreach (var (owner, parameters, key) in found)
            {
                var p = parameters.FirstOrDefault(x => x.Key == key && x.IsNumber && x.Kind == VariableKind.Integer && x.Current >= 1);
                if (p != null) return (owner + p.Key, Enumerable.Range(System.Math.Max(1, (int)p.Current - 1), 3).ToList());
            }
            return (null, null);
        }
    }
}
