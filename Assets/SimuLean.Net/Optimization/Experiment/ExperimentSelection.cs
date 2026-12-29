using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Serialization;

namespace SimuLean.Optimization
{
    /// <summary>A table the user loaded in place of a model's table: its columns and where they came from.</summary>
    public sealed class LoadedTable
    {
        public Dictionary<string, List<string>> Columns { get; set; } = new Dictionary<string, List<string>>();
        /// <summary>Where the rows came from, as shown ("loaded from arrivals_2025.csv").</summary>
        public string Origin { get; set; } = "";
    }

    /// <summary>
    /// What the user chose for the next run of a model: a scenario (null = the base: the record marked base, else the model
    /// as built), lever values that override it, and tables loaded in place of the model's. Held for a session, never saved.
    /// <see cref="Apply"/> writes it into a model's config in that order — loaded tables, the scenario's values, the lever
    /// values — every value through the study code (<see cref="Study.Apply"/>), so a lever writes the config exactly as a
    /// study factor does.
    /// </summary>
    public sealed class ExperimentSelection
    {
        /// <summary>The chosen scenario's name; null or empty = the base.</summary>
        public string Scenario { get; set; }
        /// <summary>Lever values by path, as a level is written (<c>5</c>, <c>Fifo</c>, a data set's table).</summary>
        public Dictionary<string, string> Levers { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>Loaded tables by the model's table name.</summary>
        public Dictionary<string, LoadedTable> Tables { get; } = new Dictionary<string, LoadedTable>(StringComparer.Ordinal);

        /// <summary>True when it changes nothing (the base with no lever value and no loaded table).</summary>
        public bool IsEmpty(SimulationConfig model) => Levers.Count == 0 && Tables.Count == 0 && ScenarioOf(model) == null;

        /// <summary>The scenario record chosen (by <see cref="Scenario"/>, else the one marked base), or null for the model as
        /// built (also chosen by <see cref="ScenarioComparison.AsBuilt"/>). An unknown name fails.</summary>
        public ScenarioConfig ScenarioOf(SimulationConfig model)
        {
            var list = model?.Scenarios ?? new List<ScenarioConfig>();
            if (string.IsNullOrWhiteSpace(Scenario)) return list.FirstOrDefault(s => s != null && s.Base);
            if (Scenario == ScenarioComparison.AsBuilt && !list.Exists(s => s?.Name == Scenario)) return null;   // the model as built
            return list.Find(s => s != null && s.Name == Scenario)
                   ?? throw new ArgumentException($"No scenario '{Scenario}' in the model (scenarios: " +
                                                  $"{(list.Count == 0 ? "none" : string.Join(", ", list.Select(s => s?.Name)))}).");
        }

        /// <summary>The values the selection sets on <paramref name="model"/>, path → value: the scenario's, then the levers'
        /// (a lever overrides the scenario for its path). Loaded tables are not values.</summary>
        public List<KeyValuePair<string, string>> ValuesFor(SimulationConfig model)
        {
            var values = new List<KeyValuePair<string, string>>();
            void Set(string path, string value)
            {
                int i = values.FindIndex(kv => kv.Key == path);
                if (i >= 0) values[i] = new KeyValuePair<string, string>(path, value);
                else values.Add(new KeyValuePair<string, string>(path, value));
            }
            var scenario = ScenarioOf(model);
            foreach (string text in scenario?.Values ?? new List<string>())
            {
                if (string.IsNullOrWhiteSpace(text)) continue;
                var (path, value) = ScenarioConfig.SplitValue(text);
                Set(path, value);
            }
            foreach (var kv in Levers) Set(kv.Key.Trim(), (kv.Value ?? "").Trim());
            return values;
        }

        /// <summary>Writes the selection into <paramref name="config"/> (the config of the run about to be built). A table,
        /// scenario or value that does not apply fails, naming it.</summary>
        public void Apply(SimulationConfig config)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            ApplyTables(config, Tables);
            ApplyValues(config, ValuesFor(config));
        }

        /// <summary>Writes the values (path → value) into <paramref name="config"/>, as a study writes a scenario's.</summary>
        internal static void ApplyValues(SimulationConfig config, List<KeyValuePair<string, string>> values)
        {
            // a lever may move a number of the distribution that the model has while the scenario gives it another type
            values = values.Where(kv => !DistributionKeys.Idle(kv.Key, type => values.Find(v => v.Key == type).Value)).ToList();
            if (values.Count == 0) return;
            var study = new Study(config);
            foreach (var kv in values) study.Factor(kv.Key, kv.Value);
            study.Scenario(SelectionName, values.Select(kv => kv.Value).ToArray());
            study.Apply(config, SelectionName);
        }

        /// <summary>Puts each loaded table's rows in place of the model's table of that name (an unknown name fails).</summary>
        internal static void ApplyTables(SimulationConfig config, IEnumerable<KeyValuePair<string, LoadedTable>> tables)
        {
            foreach (var kv in tables)
            {
                var t = config.Tables.Find(x => x.Name == kv.Key)
                        ?? throw new ArgumentException($"Loaded table '{kv.Key}': no data table of that name in the model.");
                t.Source = DataSourceKind.Inline;
                t.File = null; t.Sheet = null; t.Sql = null;
                t.Columns = new Dictionary<string, List<string>>();
                foreach (var c in kv.Value?.Columns ?? new Dictionary<string, List<string>>()) t.Columns[c.Key] = new List<string>(c.Value ?? new List<string>());
            }
        }

        /// <summary>A copy (its own lever and table dictionaries; a loaded table's columns are shared: they are never changed).</summary>
        public ExperimentSelection Clone()
        {
            var c = new ExperimentSelection { Scenario = Scenario };
            foreach (var kv in Levers) c.Levers[kv.Key] = kv.Value;
            foreach (var kv in Tables) c.Tables[kv.Key] = kv.Value;
            return c;
        }

        /// <summary>True when <paramref name="other"/> chooses the same: scenario, lever values and loaded tables.</summary>
        public bool SameAs(ExperimentSelection other)
        {
            if (other == null) return false;
            if ((string.IsNullOrWhiteSpace(Scenario) ? null : Scenario) != (string.IsNullOrWhiteSpace(other.Scenario) ? null : other.Scenario)) return false;
            if (Levers.Count != other.Levers.Count || Tables.Count != other.Tables.Count) return false;
            foreach (var kv in Levers) if (!other.Levers.TryGetValue(kv.Key, out string v) || v != kv.Value) return false;
            foreach (var kv in Tables) if (!other.Tables.TryGetValue(kv.Key, out var t) || !ReferenceEquals(t, kv.Value)) return false;
            return true;
        }

        private const string SelectionName = "selection";
    }
}
