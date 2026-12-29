using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Serialization;

namespace SimuLean.Optimization
{
    /// <summary>
    /// The keys of a distribution (<c>delayStrategy.uniformMin</c>) by its types, as <see cref="SamplerSpec.Fields"/> says: which
    /// type uses which, for a study that varies the type (<c>delayStrategy.strategyType</c>) and the keys together.
    /// </summary>
    public static class DistributionKeys
    {
        private const string TypeLeaf = "strategyType";

        /// <summary>The key of the type of the distribution that <paramref name="key"/> is a number or the formula of
        /// (<c>delayStrategy.uniformMin</c> → <c>delayStrategy.strategyType</c>), by the owner's declared settings; null for any other key.</summary>
        public static string TypeKeyOf(SimulationConfig model, ParameterScope scope, string owner, string key)
        {
            string type = TypePathOf(key);
            return type != null && ModelParameterCatalog.IsDistributionType(model, scope, owner, type) ? type : null;
        }

        /// <summary>The same by the text alone, of a key or a factor path (<c>team:Vans.turnaround.time.uniformMin</c>).</summary>
        internal static string TypePathOf(string path)
        {
            int dot = (path ?? "").LastIndexOf('.');
            return dot > 0 && TypesOf(path).Count > 0 ? path.Substring(0, dot + 1) + TypeLeaf : null;
        }

        /// <summary>Whether two factor paths are the type or keys of one distribution.</summary>
        internal static bool SameDistribution(string a, string b)
        {
            string Of(string p) => p.EndsWith("." + TypeLeaf, StringComparison.Ordinal) ? p : TypePathOf(p);
            return Of(a) is string one && one == Of(b);
        }

        /// <summary>Whether the type that <paramref name="values"/> give a distribution leaves the key of <paramref name="path"/> without use.</summary>
        internal static bool Idle(string path, Func<string, string> values)
            => TypePathOf(path) is string type && values(type) is string given && IsType(given) && !Uses(given, path);

        /// <summary>Whether a distribution of <paramref name="type"/> (none given: Constant) uses <paramref name="key"/>.</summary>
        public static bool Uses(string type, string key)
        {
            var leaves = LeavesOf(string.IsNullOrWhiteSpace(type) ? "Constant" : type);
            return leaves != null && Array.IndexOf(leaves, LeafOf(key)) >= 0;
        }

        /// <summary>The types that use <paramref name="key"/>.</summary>
        internal static List<string> TypesOf(string key)
            => SamplerSpec.Fields.Keys.Concat(new[] { "Expression" }).Where(t => Uses(t, key)).ToList();

        internal static string LeafOf(string key) => (key ?? "").Substring((key ?? "").LastIndexOf('.') + 1);

        internal static bool IsType(string type) => LeavesOf(type) != null;

        /// <summary>The fields a distribution of <paramref name="type"/> cannot do without.</summary>
        internal static IEnumerable<string> NeededBy(string type)
            => (LeavesOf(type) ?? new string[0]).Where(f => !SamplerSpec.Optional.Contains(f));

        /// <summary>The fields that a distribution of <paramref name="type"/> needs and its owner does not have (none for the type
        /// it has: it is built as the model has it).</summary>
        internal static List<string> Missing(ModelParameterCatalog.IConfigBag owner, string typeKey, string type)
        {
            string at = typeKey.Substring(0, typeKey.Length - TypeLeaf.Length);
            return string.Equals(type, owner.Get(typeKey) as string, StringComparison.OrdinalIgnoreCase) ? new List<string>() : NeededBy(type).Where(f => owner.Get(at + f) == null).ToList();
        }

        /// <summary>The numeric types that the distribution can take with what the model has.</summary>
        internal static List<string> TypesHeld(SimulationConfig model, ParameterScope scope, string owner, string typeKey)
        {
            var bag = ModelParameterCatalog.Bag(model, scope, owner);
            return ParameterSchema.SamplerTypes.Where(t => t != "Expression" && Missing(bag, typeKey, t).Count == 0).ToList();
        }

        // (a study's level is matched whatever its case, or is the option's position)
        private static string[] LeavesOf(string type)
        {
            type = (type ?? "").Trim();
            if (int.TryParse(type, NumberStyles.Integer, CultureInfo.InvariantCulture, out int option) && option >= 0 && option < ParameterSchema.SamplerTypes.Length)
                type = ParameterSchema.SamplerTypes[option];
            return ModelParameterCatalog.LeavesOf(type)
                   ?? ModelParameterCatalog.LeavesOf(SamplerSpec.Fields.Keys.Concat(new[] { "Expression" }).FirstOrDefault(t => string.Equals(t, type, StringComparison.OrdinalIgnoreCase)) ?? "");
        }

        /// <summary>
        /// The parameter of a distribution's key, also of one that the model does not hold because its distribution is of another
        /// type now: only where the type is varied with it. <paramref name="sample"/>: a value of it, by which a list has its length.
        /// </summary>
        public static ConfigParameter Parameter(SimulationConfig model, ParameterScope scope, string owner, string key, string sample,
                                                double? min = null, double? max = null, string name = null)
            => ConfigParameter.Of(Holding(model, scope, owner, key, sample), scope, owner, key, min, max, name);

        /// <summary>What the catalog says of the keys of <paramref name="types"/> that the distribution of
        /// <paramref name="typeKey"/> does not hold now, for whoever chooses one from a list.</summary>
        public static IReadOnlyList<ParameterInfo> InfosOf(SimulationConfig model, ParameterScope scope, string owner, string typeKey, IEnumerable<string> types)
        {
            var infos = new List<ParameterInfo>();
            string at = typeKey.Substring(0, typeKey.Length - TypeLeaf.Length);
            foreach (string leaf in types.SelectMany(t => LeavesOf(t) ?? new string[0]).Distinct())
            {
                if (ModelParameterCatalog.For(model, scope, owner).Any(p => p.Key == at + leaf)) continue;
                var info = ModelParameterCatalog.Named(Holding(model, scope, owner, at + leaf, null), scope, owner, at + leaf);
                if (info == null) continue;
                info.CurrentText = "";
                infos.Add(info);
            }
            return infos;
        }

        // the model when it holds the key, else one of the owner alone with a value there: the catalog describes what it finds
        private static SimulationConfig Holding(SimulationConfig model, ParameterScope scope, string owner, string key, string sample)
        {
            if (TypeKeyOf(model, scope, owner, key) == null || ModelParameterCatalog.Bag(model, scope, owner).Get(key) != null) return model;
            var alone = Alone(model, scope, owner);
            if (alone == null) return model;
            var type = SettingsPaths.Find(typeof(SamplerSettings), LeafOf(key)).Type;
            type = Nullable.GetUnderlyingType(type) ?? type;
            int length = Math.Max(1, (sample ?? "").Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries).Length);
            ModelParameterCatalog.Bag(alone, scope, owner).Set(key, type == typeof(double[]) ? Enumerable.Repeat(1.0, length).ToArray()
                                                                   : type == typeof(string) ? "" : (object)Activator.CreateInstance(type));
            return alone;
        }

        // a model with a copy of the owner and nothing else (null: an owner without distributions)
        private static SimulationConfig Alone(SimulationConfig model, ParameterScope scope, string owner)
        {
            var alone = new SimulationConfig();
            if (scope == ParameterScope.Element) alone.Elements.Add(ConfigCloner.DeepClone(ModelParameterCatalog.ElementNamed(model, owner)));
            else if (scope == ParameterScope.Team) alone.ResourceTeams.Add(ConfigCloner.DeepClone(ModelParameterCatalog.TeamNamed(model, owner)));
            else if (scope == ParameterScope.Downtime) alone.Downtimes.Add(ConfigCloner.DeepClone(model.Downtimes.Find(d => d.Id == owner)));
            else return null;
            return alone;
        }

        /// <summary>What the catalog says of the type of a distribution given by a formula, for whoever varies it on purpose: the
        /// numeric types. (The catalog itself does not offer it: an optimiser would swap the formula by itself.) Null for any other key.</summary>
        internal static ParameterInfo TypeInfoOfAFormula(SimulationConfig model, ParameterScope scope, string owner, string key)
        {
            if (!ModelParameterCatalog.IsDistributionType(model, scope, owner, key) || !(ModelParameterCatalog.Bag(model, scope, owner).Get(key) is string type) || type != "Expression") return null;
            var alone = Alone(model, scope, owner);
            if (alone == null) return null;
            ModelParameterCatalog.Bag(alone, scope, owner).Set(key, "Constant");
            var info = ModelParameterCatalog.Named(alone, scope, owner, key);
            if (info != null) info.CurrentText = type;
            return info;
        }
    }

    /// <summary>A parameter that only some types of its distribution use, varied beside that type: written where the type chosen
    /// uses it.</summary>
    internal sealed class ParameterOfAType : ModelParameter
    {
        public ModelParameter Parameter { get; }
        /// <summary>The variable that chooses the type.</summary>
        public int TypeIndex { get; }
        /// <summary>Its key in the model.</summary>
        public string Key { get; }
        public override DecisionVariable Variable => Parameter.Variable;

        public ParameterOfAType(ModelParameter parameter, int typeIndex, string key) { Parameter = parameter; TypeIndex = typeIndex; Key = key; }

        public bool Used(Candidate candidate) => DistributionKeys.Uses(candidate.Option(TypeIndex), Key);

        public override void Apply(SimulationConfig config, Candidate candidate, int index)
        {
            if (Used(candidate)) Parameter.Apply(config, candidate, index);
        }
    }

    // The type of a distribution varied with the keys of its types: each combination has the keys its type uses, the others n/a.
    public sealed partial class Study
    {
        // per factor: the factor that varies the type of the distribution it is a key of (−1: none), and its key; per type
        // factor, the scope, owner and key
        private int[] typeOf;
        private (ParameterScope scope, string owner, string key)?[] keys;
        private bool[] isType;
        private int typedLayouts = -1;

        private void ReadTypes()
        {
            if (typeOf != null && typeOf.Length == factors.Count && typedLayouts == layouts.Count) return;
            var read = new (ParameterScope, string, string)?[factors.Count];
            var types = new int[factors.Count];
            var chooses = new bool[factors.Count];
            var at = new Dictionary<(ParameterScope, string, string), int>();
            for (int i = 0; i < factors.Count; i++)
            {
                types[i] = -1;
                string path = factors[i].path == LayoutFactor ? null : PathOf(i);
                if (path == null) continue;
                (string scope, string owner, string key) p;
                try { p = Split(path, ModelNaming(path)); } catch (ArgumentException) { continue; }
                if (!TryScope(p.scope, out ParameterScope scope)) continue;
                read[i] = (scope, p.owner, p.key);
                if (ModelParameterCatalog.IsDistributionType(ModelNaming(path), scope, p.owner, p.key)) { chooses[i] = true; at[(scope, p.owner, p.key)] = i; }
            }
            for (int i = 0; i < factors.Count; i++)
                if (read[i] is (ParameterScope, string, string) k && DistributionKeys.TypePathOf(k.Item3) is string type && at.TryGetValue((k.Item1, k.Item2, type), out int t))
                    types[i] = t;
            keys = read; isType = chooses; typedLayouts = layouts.Count; typeOf = types;
        }

        // the factor that varies the type of the distribution factor i is a key of, or −1
        private int TypeFactor(int i) { ReadTypes(); return typeOf[i]; }

        private bool IsTypeFactor(int i) { ReadTypes(); return isType[i]; }

        // the type the scenario gives does not use the key that factor i varies
        private bool Idle(IList<string> values, int i) => TypeFactor(i) is int t && t >= 0 && !DistributionKeys.Uses(values[t], keys[i].Value.key);

        // the type factor by which factor i has no value in the scenario, or −1
        internal int TypeOfIdle(StudyScenario s, int i) => i >= 0 && Idle(s.Values, i) && s.Values[TypeFactor(i)] != NotApplicable ? TypeFactor(i) : -1;

        // the values with n/a for the keys that their distribution does not use
        private string[] WithIdle(IList<string> values)
        {
            var v = values.ToArray();
            for (int i = 0; i < v.Length; i++) if (Idle(values, i)) v[i] = NotApplicable;
            return v;
        }

        /// <summary>The values of a scenario, in factor order, with <see cref="NotApplicable"/> for those it cannot take: its layout does
        /// not have what the factor varies, or the type it gives its distribution does not use the key.</summary>
        public string[] WhereTheyApply(IEnumerable<string> values)
        {
            var given = values.ToArray();
            if (given.Length != factors.Count) return given;   // told by the scenario's own check
            string layout = LayoutOf(given);
            for (int i = 0; i < given.Length; i++) if (Lacks(layout, i)) given[i] = NotApplicable;
            return WithIdle(given);
        }

        /// <summary>Why factor <paramref name="factor"/> has no value in <paramref name="scenario"/>, or null when it has.</summary>
        public string WhyNotApplicable(StudyScenario scenario, int factor)
            => scenario.Values[factor] != NotApplicable ? null
             : TypeOfIdle(scenario, factor) >= 0
               ? $"its distribution ({scenario.Values[TypeFactor(factor)]}) does not use {FactorLabel(factor)}"
             : $"its layout does not have what {FactorLabel(factor)} sets";

        // the levels a factor takes in the scenarios (of a layout; null = of any)
        private List<string> LevelsOf(int factor, string layout = null)
            => (Scenarios.Count == 0 ? factors[factor].levels
                : Scenarios.Where(s => s.Values.Count == factors.Count && (layout == null || LayoutOf(s.Values) == layout)).Select(s => s.Values[factor]))
               .Where(v => v != null && v != NotApplicable).Select(v => v.Trim()).Distinct().ToList();

        // the combinations of a layout's levels: those of each type with the keys it uses, times the levels of the others
        private long CountOf(List<List<string>> levels)
        {
            long n = 1;
            for (int i = 0; i < levels.Count; i++)
            {
                if (TypeFactor(i) >= 0) continue;
                var with = Enumerable.Range(0, levels.Count).Where(k => TypeFactor(k) == i).ToList();
                if (with.Count == 0) { n = StudyLimits.Multiply(n, levels[i].Count); continue; }
                long sum = 0;
                foreach (string type in levels[i])
                {
                    long one = 1;
                    foreach (int k in with) if (DistributionKeys.Uses(type, keys[k].Value.key)) one = StudyLimits.Multiply(one, levels[k].Count);
                    sum = StudyLimits.Add(sum, one);
                }
                n = StudyLimits.Multiply(n, sum);
            }
            return n;
        }

        // a layout's levels once per combination of the types varied with their keys, a key its type does not use at n/a
        private IEnumerable<List<List<string>>> ByType(List<List<string>> levels)
        {
            var types = Enumerable.Range(0, levels.Count).Where(i => Enumerable.Range(0, levels.Count).Any(k => TypeFactor(k) == i)).ToList();
            var at = new int[types.Count];
            int t;
            do
            {
                var set = levels.ToList();
                for (int k = 0; k < at.Length; k++) set[types[k]] = new List<string> { levels[types[k]][at[k]] };
                for (int i = 0; i < set.Count; i++)
                    if (TypeFactor(i) is int of && of >= 0 && !DistributionKeys.Uses(set[of][0], keys[i].Value.key)) set[i] = new List<string> { NotApplicable };
                yield return set;
                t = types.Count - 1;
                while (t >= 0 && ++at[t] == levels[types[t]].Count) { at[t] = 0; t--; }
            } while (t >= 0);
        }

        /// <summary>
        /// Why the distributions the study varies cannot be built, or null: a key that no type among the levels uses, or a type
        /// that needs a number neither the study nor the model gives (it would take a value nobody chose).
        /// </summary>
        private string DistributionProblem()
        {
            for (int i = 0; i < factors.Count; i++)
            {
                int t = TypeFactor(i);
                if (t < 0 || Scenarios.Count > 0) continue;   // (scenarios given one by one have n/a there: ValuesNotUsed)
                var types = LevelsOf(t);
                // (a level that is no distribution has its own error)
                if (types.Count == 0 || types.Any(l => !DistributionKeys.IsType(l) || DistributionKeys.Uses(l, keys[i].Value.key))) continue;
                return $"Factor '{FactorLabel(i)}': '{DistributionKeys.LeafOf(keys[i].Value.key)}' is a key of {Or(DistributionKeys.TypesOf(keys[i].Value.key))}, and " +
                       $"'{FactorLabel(t)}' only takes {Listed(types)}. Leave the factor out, or add that type to the levels.";
            }
            for (int t = 0; t < factors.Count; t++)
            {
                if (!IsTypeFactor(t)) continue;
                var (scope, owner, key) = keys[t].Value;
                string at = key.Substring(0, key.LastIndexOf('.') + 1);
                foreach (string layout in LayoutsRun())
                {
                    if (Lacks(layout, t) || !LayoutNames.Contains(layout) && layout != OpenLayout) continue;
                    var bag = ModelParameterCatalog.Bag(ModelOf(layout), scope, owner);
                    // (without the factor, the scenarios name no layout: all run the one that is open)
                    foreach (string type in LevelsOf(t, factors.Exists(f => f.path == LayoutFactor) ? layout : null))
                    {
                        var missing = DistributionKeys.Missing(bag, key, type).FindAll(f => !Enumerable.Range(0, factors.Count).Any(i => TypeFactor(i) == t && keys[i].Value.key == at + f));
                        if (missing.Count == 0) continue;
                        string label = PathOf(t), before = label.StartsWith("element:", StringComparison.Ordinal) ? label.Substring("element:".Length) : label;
                        before = before.Substring(0, before.LastIndexOf('.') + 1);
                        return $"Factor '{FactorLabel(t)}': {type} needs {string.Join(" and ", missing)}, which neither the model{(layout == BaseLayout ? "" : $" (layout '{layout}')")} nor the study gives. " +
                               $"Add {(missing.Count == 1 ? "it as a factor" : "them as factors")}: {string.Join(";", missing.Select(f => before + f + "=…"))}; or leave {type} out of the levels.";
                    }
                }
            }
            return null;
        }

        private static string Or(List<string> names) => names.Count < 2 ? string.Concat(names) : string.Join(", ", names.Take(names.Count - 1)) + " or " + names[names.Count - 1];

        /// <summary>Which types of a distribution leave a factor of the study without use: a line per type factor and type.</summary>
        internal List<string> UnusedByType()
        {
            var lines = new List<string>();
            for (int t = 0; t < factors.Count; t++)
            {
                var with = Enumerable.Range(0, factors.Count).Where(i => TypeFactor(i) == t).ToList();
                if (with.Count == 0) continue;
                foreach (string type in LevelsOf(t))
                {
                    var idle = with.Where(i => !DistributionKeys.Uses(type, keys[i].Value.key)).Select(FactorLabel).ToList();
                    if (idle.Count > 0) lines.Add($"With {FactorLabel(t)} = {type}, {string.Join(", ", idle)} {(idle.Count == 1 ? "is" : "are")} not used: {NotApplicable} there, not run once per level.");
                }
            }
            return lines;
        }

        /// <summary>The factors that some type of the study does not use, though its design gives them a value in every scenario: a line
        /// per factor. The scenarios run; what is read of such an effect is not the factor's alone.</summary>
        private List<string> MixedByDesign()
        {
            var lines = new List<string>();
            for (int i = 0; i < factors.Count; i++)
            {
                int t = TypeFactor(i);
                if (t < 0) continue;
                var idle = LevelsOf(t).FindAll(type => !DistributionKeys.Uses(type, keys[i].Value.key));
                if (idle.Count > 0)
                    lines.Add($"design {Design}: {FactorLabel(i)} is not used with {FactorLabel(t)} = {Listed(idle)}, so its effect is mixed with that of the type: its value changes nothing in " +
                              "those scenarios. To see it alone, study the type that uses it by itself, or run every combination (no design).");
            }
            return lines;
        }

        // the values that scenarios given one by one had for a key that their distribution does not use, now n/a
        private readonly HashSet<(StudyScenario scenario, int factor)> notUsed = new HashSet<(StudyScenario, int)>();

        /// <summary>The values given that are not used, because the scenario gives the distribution a type without that key: a line per
        /// scenario, the first few.</summary>
        private List<string> ValuesNotUsed()
        {
            const int Most = 5;
            var lines = new List<string>();
            var with = notUsed.GroupBy(x => x.scenario, x => x.factor).ToList();
            foreach (var given in with.Take(Most))
                foreach (var of in given.GroupBy(TypeFactor))
                {
                    bool one = of.Count() == 1;
                    lines.Add($"Scenario '{given.Key.Name}': its distribution ({given.Key.Values[of.Key]}) does not use {string.Join(", ", of.Select(FactorLabel))}, so the {(one ? "value is" : "values are")} not used ({NotApplicable}).");
                }
            if (with.Count > Most) lines.Add($"{with.Count - Most} more scenarios give values that their distribution does not use.");
            return lines;
        }

        /// <summary>The scenarios given one by one that are the same because the type of their distribution does not use what would
        /// tell them apart: a line per group. They run, and give the same results.</summary>
        public List<string> ScenariosAlike()
        {
            var lines = new List<string>();
            if (Scenarios.Count < 2 || FromLevels || !Enumerable.Range(0, factors.Count).Any(i => TypeFactor(i) >= 0)) return lines;
            foreach (var same in Scenarios.Where(s => s.Values.Count == factors.Count && Enumerable.Range(0, factors.Count).Any(i => s.Values[i] == NotApplicable && Idle(s.Values, i)))
                                          .GroupBy(s => string.Join("\n", s.Values)).Where(g => g.Count() > 1))
            {
                var first = same.First();
                int idle = Enumerable.Range(0, factors.Count).First(i => first.Values[i] == NotApplicable && Idle(first.Values, i));
                lines.Add($"Scenarios {string.Join(", ", same.Take(5).Select(s => $"'{s.Name}'"))}{(same.Count() > 5 ? $" and {same.Count() - 5} more" : "")} are the same: with " +
                          $"{FactorLabel(TypeFactor(idle))} = {first.Values[TypeFactor(idle)]}, {FactorLabel(idle)} is not used. Keep one of them.");
            }
            return lines;
        }

        /// <summary>
        /// The parameters of a search by factor path — a range (two values) or options, as <see cref="ParameterOf"/> and
        /// <see cref="OptionsOf"/> read them — together: the keys of the types that a distribution may take go with the factor
        /// that chooses the type, and have no part in a candidate whose type does not use them.
        /// </summary>
        public List<ModelParameter> SearchOver(IReadOnlyList<(string path, string[] values, bool options)> given)
        {
            var study = new Study(model, copy: false) { TableLoader = TableLoader };
            foreach (var g in given) study.Factor(g.path, g.values);
            if (study.DistributionProblem() is string problem) throw new ArgumentException(problem);
            // (the types to try are those given: a choice given as a range is searched over every option)
            return given.Select((g, i) => study.OfItsType(i, g.options || study.IsTypeFactor(i) ? study.OptionsOf(g.path, g.values) : study.ParameterOf(g.path, g.values))).ToList();
        }

        /// <summary>The same for parameters already built (the Optimizer's), in their order.</summary>
        public static List<ModelParameter> SearchOver(SimulationConfig model, IReadOnlyList<ModelParameter> parameters)
        {
            var study = new Study(model, copy: false);
            foreach (var p in parameters) study.Factor(p, p.Variable.Options.ToArray());
            if (study.DistributionProblem() is string problem) throw new ArgumentException(problem);
            return parameters.Select((p, i) => study.OfItsType(i, p)).ToList();
        }

        private ModelParameter OfItsType(int factor, ModelParameter parameter)
            => TypeFactor(factor) is int t && t >= 0 ? new ParameterOfAType(parameter, t, keys[factor].Value.key) : parameter;
    }
}
