using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Experimentation.Controller;
using SimuLean.Experimentation.Core;
using SimuLean.Optimization;
using UnityEngine;
using static SimuLean.Unity.Editor.TourParts;

namespace SimuLean.Unity.Editor
{
    /// <summary>The experiment that several tutorials ask to make: one parameter, a scenario for each of its values, and what is measured. It says what there is of it,
    /// points at the control where the next piece goes and makes what is missing.</summary>
    internal sealed class TourStudy
    {
        internal const int Runs = 10;

        /// <summary>Whether its elements are in the model: without them there is nothing to make.</summary>
        public Func<bool> Ready;
        /// <summary>How the card says the parameter.</summary>
        public string Parameter;
        public Func<ParameterSpec, bool> IsParameter;
        public Func<ParameterSpec> NewParameter;
        /// <summary>The name of each scenario, its value, and how the card says it.</summary>
        public (string name, string value, string said)[] Scenarios;
        public (string said, Func<MetricSpec, bool> which, Func<MetricSpec> make)[] Metrics;

        private static Experimenter There => The<Experimenter>();
        private bool Varies => There is Experimenter e && e.Parameters.Any(IsParameter);
        private ExperimentScenario Of(Experimenter e, string value) => e?.Scenarios.FirstOrDefault(s => string.Equals(ValueOf(e, s, IsParameter), value, StringComparison.OrdinalIgnoreCase));
        private bool Measured(Func<MetricSpec, bool> which) => There is Experimenter e && e.Metrics.Any(which);

        public Tour.Step Step(string name, string text) => new Tour.Step { Name = name, Text = text, Parts = Parts, Marks = Marks, Help = Make };

        private (string, bool)[] Parts()
        {
            var parts = new List<(string, bool)> { ("An Experimenter", There != null), ("Parameter: " + Parameter, Varies) };
            foreach (var s in Scenarios) parts.Add(($"A scenario with {s.said}", Of(There, s.value) != null));
            parts.Add(($"{RunsOfEach}: {Runs}", RunsEach(There, Runs)));
            foreach (var m in Metrics) parts.Add(("Metric: " + m.said, Measured(m.which)));
            return parts.ToArray();
        }

        private IEnumerable<string> Marks()
        {
            var e = There;
            return WayToTheRest<Experimenter>(
                (Varies, "Parameters", OneMore("Parameter", e?.Parameters, IsParameter)),
                (Scenarios.All(s => Of(e, s.value) != null), "Scenarios", NextScenario(e)),
                (RunsEach(e, Runs), "Scenarios", RunsOfEach),
                (Metrics.All(m => Measured(m.which)), "Metrics", OneMore("Metric", e?.Metrics, m => Metrics.Any(x => x.which(m)))));
        }

        /// <summary>Makes what is missing; what the person has made stays.</summary>
        public void Make()
        {
            if (!Ready()) return;
            var e = There;
            if (e == null) e = SimuLeanWindow.CreateTool<Experimenter>("Experimenter");
            Vary(e, (IsParameter, NewParameter(), Scenarios[0].value));
            Edit(e, x =>
            {
                foreach (var (name, value, _) in Scenarios)
                {
                    var row = Of(x, value);
                    if (row == null)
                    {
                        row = RowToWrite(x);
                        if (row == null) x.Scenarios.Add(row = new ExperimentScenario());
                        row.parameterValues = new List<string> { value };
                        row.scenarioName = name;
                    }
                    // begun and not named, or named as another
                    if (string.IsNullOrWhiteSpace(row.scenarioName) || row.scenarioName.StartsWith("Scenario", StringComparison.Ordinal) || x.Scenarios.Any(s => s != row && s.scenarioName == row.scenarioName)) row.scenarioName = name;
                }
                foreach (var s in x.Scenarios) s.replications = Mathf.Max(s.replications, Runs);
                foreach (var m in Metrics) if (!Measured(m.which)) x.Metrics.Add(m.make());
            });
        }

        /// <summary>What each scenario gave in one of the metrics.</summary>
        public string Compare(int metric, string unit) => Compared(Metrics[metric].which, unit);
    }
}
