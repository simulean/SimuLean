using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Results;
using SimuLean.Serialization;

namespace SimuLean.Optimization
{
    // The layouts of a study: whole models, each a level of the factor "layout".
    public sealed partial class Study
    {
        /// <summary>The factor whose levels are layouts: whole models given by name (<see cref="Layout"/>).</summary>
        public const string LayoutFactor = "layout";
        /// <summary>The level of <see cref="LayoutFactor"/> that is the study's own model.</summary>
        public const string BaseLayout = "base";
        /// <summary>The value of a factor in a scenario whose layout does not have what it varies, or whose distribution, of
        /// another type there, does not use it.</summary>
        public const string NotApplicable = "n/a";

        /// <summary>What the results' metadata call the fingerprint of a layout's model: this, then the layout's name.</summary>
        public const string LayoutKey = "layout:";

        /// <summary>What the results' metadata call what a layout's model has that the base's has not, and the other way round:
        /// this, then the layout's name.</summary>
        public const string LayoutChangesKey = "layout_changes:";
        private const int ChangesKept = 8;

        /// <summary>What the results' metadata call the values that a study's factors and scenarios put in place of a layout's own.</summary>
        public const string LayoutValuesKey = "layout_values_replaced";

        /// <summary>What the results' metadata call <see cref="ModelRoot"/>.</summary>
        public const string ModelRootKey = "model_root";
        /// <summary>The <see cref="ModelRoot"/> of a model that is the whole scene.</summary>
        public const string WholeScene = "/";
        /// <summary>Which part of its scene the model is, for who makes its layouts again: the path of an object,
        /// <see cref="WholeScene"/>, or null (not said). Written in the results of a study with layouts.</summary>
        public string ModelRoot;

        /// <summary>The layout that the study's own model is, when it was read from a scene that shows one; null: the base.</summary>
        public string OpenLayout { get; private set; }

        /// <summary>Says that the study's own model is the layout <paramref name="name"/> (null: the base), before the study puts
        /// run settings of its own on it: its results and its scenario without factors carry the name.</summary>
        public Study AsLayout(string name)
        {
            if (string.IsNullOrEmpty(name)) return this;
            OpenLayout = name;
            fingerprints[name] = ModelComparison.Fingerprint(model);
            return this;
        }

        private readonly Dictionary<string, string> fingerprints = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly List<(string name, SimulationConfig model)> layouts = new List<(string, SimulationConfig)>();
        private readonly Dictionary<(string layout, int factor), bool> lacking = new Dictionary<(string, int), bool>();

        /// <summary>The layouts the factor <c>layout</c> may take: <see cref="BaseLayout"/>, then those given.</summary>
        public IReadOnlyList<string> LayoutNames => new[] { BaseLayout }.Concat(layouts.Select(l => l.name)).ToList();

        /// <summary>
        /// Adds a layout: the model with other places, elements or connections, as extracted (a copy is kept). It runs with
        /// the study's own run settings — horizon, warm-up, end conditions, time unit, calendar —: a layout that has others is
        /// refused, since its results would not compare. Give the layouts before the factors and metrics that name what only
        /// they have.
        /// </summary>
        public Study Layout(string name, SimulationConfig layoutModel)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A layout needs a name.");
            if (layoutModel == null) throw new ArgumentNullException(nameof(layoutModel));
            name = name.Trim();
            if (LayoutNames.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException($"layout '{name}': the study already has one of that name.");
            var other = RunSettings(layoutModel);
            var changed = RunSettings(model).Where(s => other[s.Key] != s.Value).Select(s => $"{s.Key} ({s.Value} -> {other[s.Key]})").ToList();
            if (changed.Count > 0)
                throw new ArgumentException($"layout '{name}' changes the run settings {string.Join(", ", changed)}: its results would not compare. Change them in the base.");
            // as given: the study may put its own run settings on them later
            if (layouts.Count == 0) fingerprints[BaseLayout] = ModelComparison.Fingerprint(model);
            fingerprints[name] = ModelComparison.Fingerprint(layoutModel);
            layouts.Add((name, layoutModel.Clone()));
            lacking.Clear();
            return this;
        }

        private static Dictionary<string, string> RunSettings(SimulationConfig m)
        {
            string T(double v) => v.ToString("R", CultureInfo.InvariantCulture);
            // by name: an extracted model's ids carry the editor's object numbers, others each time the scene is opened
            string NameOf(string id) => m.Elements.Find(e => e != null && e.Id == id)?.Name ?? id;
            return new Dictionary<string, string>
            {
                ["horizon"] = T(m.MaxSimulationTime), ["warm-up"] = T(m.WarmupTime), ["time unit"] = T(m.TimeUnitSeconds),
                ["start date"] = (m.StartDateTime ?? "").Trim(), ["stop at a count"] = T(m.StopAtCount), ["stop at"] = m.StopAtCount > 0 ? string.Join(", ", (m.StopAt ?? new List<string>()).Select(NameOf).OrderBy(n => n, StringComparer.Ordinal)) : "",
                ["stop when empty"] = m.StopWhenEmpty.ToString(), ["stop when no progress"] = T(m.StopWhenNoProgressFor),
            };
        }

        /// <summary>The model of a layout (the study's own copy: read it, do not change it), with the study's run settings.</summary>
        public SimulationConfig ModelOf(string layout)
        {
            if (layout == BaseLayout || layout == OpenLayout) return model;
            var m = layouts.Find(l => l.name == layout).model
                    ?? throw new ArgumentException($"Factor 'layout': no layout '{layout}' in the study (layouts: {string.Join(", ", LayoutNames)})." +
                                                   NameSuggestions.DidYouMean(layout ?? "", LayoutNames));
            // the study may have set its own after the layouts were given (a warm-up, an end condition)
            m.MaxSimulationTime = model.MaxSimulationTime;
            m.WarmupTime = model.WarmupTime;
            m.StopWhenNoProgressFor = model.StopWhenNoProgressFor;
            m.StopWhenEmpty = model.StopWhenEmpty;
            return m;
        }

        /// <summary>The value of a factor in a layout as a level is written, <see cref="NotApplicable"/> when the layout does not
        /// have what the factor varies, null when it has none to show.</summary>
        public string CurrentLevel(string path, string layout)
        {
            path = (path ?? "").Trim();
            if (path == LayoutFactor) return layout;
            var m = ModelOf(layout);
            return OwnerOf(path) is (string, string) o && !Has(m, o) ? NotApplicable : LevelOf(m, path);
        }

        /// <summary>False when the layout does not have what the factor varies: its value there is <see cref="NotApplicable"/>.</summary>
        public bool Applies(string layout, int factor) => !Lacks((layout ?? "").Trim(), factor);

        /// <summary>
        /// The scenarios whose value takes back what their layout changes: the layout sets it otherwise than the base, and the
        /// scenario gives the base's. A line each; it may be meant, but it is what a value left as it was does.
        /// </summary>
        public List<string> LayoutValuesTakenBack()
        {
            var lines = new List<string>();
            if (layouts.Count == 0 || FromLevels) return lines;
            foreach (var s in Scenarios)
            {
                string layout = LayoutOf(s.Values);
                if (layout == BaseLayout) continue;
                for (int i = 0; i < factors.Count && i < s.Values.Count; i++)
                {
                    if (factors[i].path == LayoutFactor || Lacks(layout, i) || Lacks(BaseLayout, i) || !(PathOf(i) is string path)) continue;
                    string own = LevelOf(ModelOf(layout), path), ofBase = LevelOf(model, path);
                    if (own != null && ofBase != null && !SameLevel(own, ofBase) && SameLevel(s.Values[i], ofBase))
                        lines.Add($"Scenario '{s.Name}' gives {FactorLabel(i)} = {ofBase}, as in the base; its layout '{layout}' has {own}.");
                }
            }
            return lines;
        }

        /// <summary>
        /// The layouts whose own value a factor crossed with them never leaves alone: the layout sets it otherwise than the
        /// base, and its scenarios give it other values. A line each. What is compared then is not the layout as it was made.
        /// Scenarios written by hand say their value beside their layout: <see cref="LayoutValuesTakenBack"/> is for them.
        /// </summary>
        public List<string> LayoutValuesReplaced()
        {
            var lines = new List<string>();
            if (layouts.Count == 0 || Scenarios.Count > 0 && !FromLevels) return lines;
            int at = factors.FindIndex(f => f.path == LayoutFactor);
            foreach (string layout in LayoutsRun())
            {
                if (layout == BaseLayout || !LayoutNames.Contains(layout)) continue;
                for (int i = 0; i < factors.Count; i++)
                {
                    if (i == at || Lacks(layout, i) || !(PathOf(i) is string path)) continue;
                    // what the base does not have at all is not a value that the layout changes in it
                    string own = LevelOf(ModelOf(layout), path), ofBase = Lacks(BaseLayout, i) ? null : LevelOf(model, path);
                    if (own == null || ofBase == null || SameLevel(own, ofBase)) continue;
                    var given = (Scenarios.Count > 0 ? Scenarios.Where(s => LayoutOf(s.Values) == layout).Select(s => s.Values[i]) : factors[i].levels)
                                .Where(v => v != NotApplicable && !SameLevel(v, own)).Distinct().ToList();
                    if (given.Count == 0) continue;
                    lines.Add($"Layout '{layout}' sets {FactorLabel(i)} = {own} (the base has {ofBase}); the factor replaces it by {Listed(given)}. To compare the layout " +
                              "as it is, leave the factor out, or write the scenarios one by one and give it its own value.");
                }
            }
            return lines;
        }

        /// <summary>The scenarios were taken from the combinations of the levels (a filter), not written one by one.</summary>
        internal bool FromLevels;

        private static string Listed(List<string> values)
        {
            const int Most = 6;
            if (values.Count > Most) return string.Join(", ", values.Take(Most)) + $" and {values.Count - Most} more values";
            return values.Count == 1 ? values[0] : string.Join(", ", values.Take(values.Count - 1)) + " and " + values[values.Count - 1];
        }

        private static bool SameLevel(string a, string b)
        {
            a = (a ?? "").Trim(); b = (b ?? "").Trim();
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase)
                   || double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out double x) && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out double y) && x == y;
        }

        /// <summary>Writes in the results the fingerprint of each layout they ran, to tell later whether it has changed, what
        /// each changes in the base (the first <see cref="ChangesKept"/> differences), and which of a layout's own values the study replaced.</summary>
        public void DescribeLayouts(ResultSet set)
        {
            if (layouts.Count == 0 && OpenLayout == null || set == null) return;
            if (ModelRoot != null) set.Metadata.Add(new KeyValuePair<string, string>(ModelRootKey, ModelRoot));
            foreach (string name in LayoutsRun())
                if (fingerprints.TryGetValue(name, out string text)) set.Metadata.Add(new KeyValuePair<string, string>(LayoutKey + name, text));
            if (layouts.Count > 0)
                foreach (string name in LayoutsRun().Where(n => n != BaseLayout && LayoutNames.Contains(n)))
                {
                    var changes = ModelComparison.Changes(model, ModelOf(name));
                    set.Metadata.Add(new KeyValuePair<string, string>(LayoutChangesKey + name, changes.Count == 0 ? "nothing that a run reads"
                        : string.Join("; ", changes.Take(ChangesKept)) + (changes.Count > ChangesKept ? $"; and {changes.Count - ChangesKept} more" : "")));
                }
            var undone = LayoutValuesReplaced().Concat(LayoutValuesTakenBack()).ToList();
            if (undone.Count > 0) set.Metadata.Add(new KeyValuePair<string, string>(LayoutValuesKey, string.Join(" ", undone)));
        }

        // the layout of a scenario: its value of the factor, the base without one
        private string LayoutOf(IList<string> values)
        {
            int i = factors.FindIndex(f => f.path == LayoutFactor);
            return i < 0 ? BaseLayout : (values[i] ?? "").Trim();
        }

        /// <summary>The layout that <paramref name="scenario"/> runs, or null in a study of one layout.</summary>
        public string LayoutOf(StudyScenario scenario) => factors.Any(f => f.path == LayoutFactor) ? LayoutOf(scenario.Values) : null;

        /// <summary>The layouts the study's scenarios run.</summary>
        public IReadOnlyList<string> LayoutsRun()
        {
            int i = factors.FindIndex(f => f.path == LayoutFactor);
            if (i < 0) return new[] { OpenLayout ?? BaseLayout };
            return (Scenarios.Count > 0 ? Scenarios.Select(s => s.Values[i]) : factors[i].levels).Select(v => (v ?? "").Trim()).Distinct().ToList();
        }

        // the factors' levels, once per layout: a factor on something the layout does not have takes only n/a
        private IEnumerable<List<List<string>>> LevelSets()
        {
            int at = factors.FindIndex(f => f.path == LayoutFactor);
            if (at < 0) { yield return factors.Select(f => f.levels).ToList(); yield break; }
            foreach (string layout in factors[at].levels)
                yield return factors.Select((f, i) => i == at ? new List<string> { layout }
                                                    : Lacks((layout ?? "").Trim(), i) ? new List<string> { NotApplicable } : f.levels).ToList();
        }

        private void CheckApplicable(StudyScenario s)
        {
            string layout = LayoutOf(s.Values);
            for (int i = 0; i < factors.Count; i++)
            {
                if (Lacks(layout, i) && s.Values[i] != NotApplicable)
                    throw new InvalidOperationException($"Scenario '{s.Name}' gives '{FactorLabel(i)}', which layout '{layout}' does not have: leave it out of that scenario.");
                // (a study may give every value in every scenario)
                if (s.Values[i] != NotApplicable && Idle(s.Values, i)) { s.Values[i] = NotApplicable; notUsed.Add((s, i)); }
                if (s.Values[i] == NotApplicable && TypeFactor(i) >= 0 && !Lacks(layout, i) && !Idle(s.Values, i))
                    throw new InvalidOperationException($"Scenario '{s.Name}' gives no value for '{FactorLabel(i)}', which its distribution ({s.Values[TypeFactor(i)]}) uses: give it one.");
            }
        }

        // ── what a layout has ────────────────────────────────────────────────

        private IEnumerable<SimulationConfig> Models => new[] { model }.Concat(layouts.Select(l => l.model));

        private static bool Has(SimulationConfig m, (string scope, string owner) o) => OwnerNames(m, o.scope).Contains(o.owner);

        // the owner of a path as the models of the study name it (the longest name of any of them), or null
        private (string scope, string owner)? OwnerOf(string path)
        {
            (string scope, string owner)? best = null;
            foreach (var m in Models)
            {
                (string scope, string owner, string key) p;
                try { p = Split(path, m); } catch (ArgumentException) { continue; }
                if (Has(m, (p.scope, p.owner)) && (best == null || p.owner.Length > best.Value.owner.Length)) best = (p.scope, p.owner);
            }
            return best;
        }

        private static (string scope, string owner)? OwnerOf(ModelParameter p)
        {
            switch (p)
            {
                case ConfigParameter c: return (c.Scope.ToString().ToLowerInvariant(), c.Owner);
                case OptionsParameter o: return OwnerOf(o.Parameter);
                case TextSettingParameter t: return (t.Scope.ToString().ToLowerInvariant(), t.Owner);
                case ScheduleSequenceParameter s: return ("element", s.Element);
                case ScheduleBinaryParameter b: return ("element", b.Element);
                default: return null;
            }
        }

        // the path of a factor, also of one given as a parameter of the model; null when it has none
        private string PathOf(int factor)
        {
            if (factors[factor].path != null) return factors[factor].path;
            var p = extraParameters[ExtraIndex(factor)];
            string key = p is ConfigParameter c ? c.Info.Key : p is OptionsParameter o ? o.Parameter.Info.Key : (p as TextSettingParameter)?.Key;
            return key != null && OwnerOf(p) is (string scope, string owner) ? $"{scope}:{owner}.{key}" : null;
        }

        // the base when it has the path's owner, or none has; else the first layout that has it
        private SimulationConfig ModelNaming(string path)
            => layouts.Count > 0 && OwnerOf((path ?? "").Trim()) is (string, string) o ? Models.First(m => Has(m, o)) : model;

        private SimulationConfig ModelNaming(ModelMetric m)
        {
            var o = (m.Scope.ToString().ToLowerInvariant(), m.Target);
            return Models.FirstOrDefault(x => Has(x, o)) ?? model;
        }

        // the layout does not have what the factor varies, and another does (a name none has keeps its own error)
        private bool Lacks(string layout, int factor)
        {
            if (layouts.Count == 0 || factors[factor].path == LayoutFactor || !LayoutNames.Contains(layout)) return false;
            if (lacking.TryGetValue((layout, factor), out bool known)) return known;
            var owner = factors[factor].path != null ? OwnerOf(factors[factor].path) : OwnerOf(extraParameters[ExtraIndex(factor)]);
            return lacking[(layout, factor)] = owner is (string, string) o && !Has(ModelOf(layout), o) && Models.Any(m => Has(m, o));
        }

        private bool Lacks(string layout, ModelMetric m)
        {
            if (layouts.Count == 0 || !LayoutNames.Contains(layout)) return false;
            var o = (m.Scope.ToString().ToLowerInvariant(), m.Target);
            return !Has(ModelOf(layout), o) && Models.Any(x => Has(x, o));
        }

        // the problem of each layout, made once: a scenario's by its values
        private Func<IList<string>, SimulationObjective> Objectives(bool copy = true)
        {
            if (Scenarios.Count > 0) CheckExplicitScenarios();
            if (DistributionProblem() is string problem) throw new ArgumentException(problem);
            var made = new Dictionary<string, SimulationObjective>(StringComparer.Ordinal);
            return values =>
            {
                string layout = LayoutOf(values);
                if (!made.TryGetValue(layout, out var o)) made[layout] = o = Objective(layout, copy);
                return o;
            };
        }

        /// <summary>A factor that a scenario's model already carries (its layout) or cannot take (<see cref="NotApplicable"/>).</summary>
        private sealed class NothingToApply : ModelParameter
        {
            public override DecisionVariable Variable { get; }
            public NothingToApply(string name) => Variable = DecisionVariable.Choice(name, new[] { NotApplicable });
            public override void Apply(SimulationConfig config, Candidate candidate, int index) { }
        }
    }
}
