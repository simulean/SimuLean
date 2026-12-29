using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SimuLean.Experimentation.Controller;
using SimuLean.Optimization;
using SimuLean.Results;
using SimuLean.Results.Live;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The comparison of the scene's layouts asked for in the Layouts section: each ticked layout run as it is, on the same
    /// seeds, with the metrics and run settings of an Experimenter or, without one, the model's KPIs. The runs go on in the
    /// background; the result is also the last result set of the session.
    /// </summary>
    internal static class LayoutComparison
    {
        internal static bool Running { get; private set; }
        internal static int Done { get; private set; }
        internal static int Total { get; private set; }
        /// <summary>What went wrong with the last one, or null.</summary>
        internal static string Problem { get; private set; }

        /// <summary>The last comparison, when it is of the open scene: the table, and the results it reads.</summary>
        internal static ScenarioComparison Table => scenePath == SceneManager.GetActiveScene().path ? table : null;
        internal static ResultSet Results => Table != null ? results : null;

        /// <summary>Something to draw again.</summary>
        internal static event Action Changed;

        private static ScenarioComparison table;
        private static ResultSet results;
        private static string scenePath;
        private static CancellationTokenSource cancellation;

        /// <summary>The study of <paramref name="layouts"/> (names, the base among them or not) on the open scene, which must be
        /// its base as saved: a scenario each.</summary>
        internal static Study StudyOf(IReadOnlyList<string> layouts, Experimenter experimenter, int replications, List<string> warnings)
        {
            if (layouts.Count < 2) throw new ArgumentException("Tick two layouts or more to compare.");
            Study study;
            var kpis = new List<(string name, string path)>();
            if (experimenter == null || experimenter.Metrics.Count == 0)
            {   // looked at first: the layouts take some seconds to make
                try { kpis = ScenarioComparison.MetricsOf(SceneStudy.ModelOf()); }
                catch (ArgumentException)
                {
                    throw new ArgumentException("The model has no KPIs to compare: write them in the Simulation Clock (Model KPIs), or add an Experimenter with the metrics that matter and choose it here.");
                }
            }
            if (experimenter != null)
            {
                var (e, models) = LayoutExperiments.ModelsFor(experimenter, layouts, warnings);
                study = e.LayoutStudy(layouts, models);
            }
            else
            {
                var models = LayoutExperiments.Models(layouts, null, warnings);
                study = SceneStudy.Of();
                foreach (var m in models) study.Layout(m.Key, m.Value);
                study.Factor(Study.LayoutFactor, layouts.ToArray());
                foreach (string name in layouts) study.Scenario(name, name);
            }
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (name, path) in kpis)
            {
                string id = ScenarioComparison.MetricName(name);
                for (int k = 2; !used.Add(id); k++) id = ScenarioComparison.MetricName(name) + "_" + k;
                study.Metric(id, path);
            }
            study.Replications = Math.Max(1, replications);
            study.Name = $"Layouts_{SceneManager.GetActiveScene().name}_{DateTime.Now:yyyyMMdd_HHmmss}";
            study.EnsureSize();
            if (study.Validate() is string problem) throw new InvalidOperationException(problem);
            return study;
        }

        /// <summary>Runs the study in the background and keeps its table. What keeps it from starting is thrown.</summary>
        internal static void Start(IReadOnlyList<string> layouts, Experimenter experimenter, int replications)
        {
            if (Running) return;
            Problem = null;
            var warnings = new List<string>();
            var study = StudyOf(layouts, experimenter, replications, warnings);
            Run(study, layouts);
            if (warnings.Count > 0) Problem = string.Join("\n", warnings);
        }

        private static async void Run(Study study, IReadOnlyList<string> layouts)
        {
            string scene = SceneManager.GetActiveScene().name, path = SceneManager.GetActiveScene().path, root = ResultsOutput.ProjectRoot;
            var displays = KpiDisplay.ParseAll(study.Model.KpiDisplay);
            var executor = ExternalRunner.Prepare();   // main thread
            cancellation = new CancellationTokenSource();
            var token = cancellation.Token;
            Done = 0;
            Total = (int)Math.Min(int.MaxValue, study.RunCount);
            Running = true;
            Changed?.Invoke();
            try
            {
                var set = await Task.Run(() => executor.Run(study, token, (n, _) => Done = n));
                if (token.IsCancellationRequested) return;
                set.Model = scene;
                Keep(set, layouts, displays, path);
                ResultsOutput.Keep(set, ResultFormats.None, root);
                if (table.Scenarios.FirstOrDefault(s => s.FailedRuns > 0) is ComparisonScenario failed)
                    Problem = (Problem != null ? Problem + "\n" : "") + $"'{failed.Name}': {failed.FailedRuns} of {failed.Runs} runs failed ({failed.FirstError}).";
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Problem = e.GetBaseException().Message; }
            finally { Running = false; Changed?.Invoke(); }
        }

        internal static void Stop() => cancellation?.Cancel();

        /// <summary>The table of <paramref name="set"/>: the differences are against the base, or the first layout without it.</summary>
        internal static void Keep(ResultSet set, IReadOnlyList<string> layouts, List<KpiDisplay> displays, string path)
        {
            set.Confidence = SimuLeanProjectSettings.Load().confidence;
            results = set;
            table = ScenarioComparison.Of(set, layouts.Contains(Study.BaseLayout) ? Study.BaseLayout : layouts[0], displays);
            scenePath = path;
        }

        internal static void Forget() { table = null; results = null; Problem = null; }
    }
}
