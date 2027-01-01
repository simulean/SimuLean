using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using SimuLean.Serialization;
using SimuLean.Unity;

namespace SimuLean.Optimization
{
    /// <summary>What a parameter of the scene changes.</summary>
    public enum ParameterTarget
    {
        /// <summary>Any parameter of an element (its catalog: capacity, times, options, vectors, user properties…).</summary>
        Element,
        /// <summary>Any parameter of a resource team (members, speed, load times…).</summary>
        Team,
        /// <summary>The order of the jobs of a source's schedule table.</summary>
        ScheduleSequence,
        /// <summary>One yes / no decision per row of a source's schedule table, written to a column.</summary>
        ScheduleBinary,
        /// <summary>Any parameter of a downtime (times to failure / repair, mode…).</summary>
        Downtime,
        /// <summary>A reaction's parameters: enabled, its actions' numbers and stop durations.</summary>
        Reaction,
    }

    /// <summary>
    /// A parameter of the scene to optimise or vary (Optimizer, Experimenter): the scene object, which of its catalog
    /// parameters (<see cref="ModelParameterCatalog"/>: every key its config has, of any kind) and the range of a number.
    /// Turned into a <see cref="ModelParameter"/> over the extracted config, so it works the same in every run.
    /// </summary>
    [Serializable]
    public class ParameterSpec
    {
        [Tooltip("Name of the parameter in results and reports (empty = owner.key).")]
        public string name = "";
        public ParameterTarget target = ParameterTarget.Element;
        [Tooltip("The element (Element, Schedule…).")]
        public SElement element;
        [Tooltip("The resource team (Team).")]
        public UnityResourceTeam team;
        [Tooltip("The downtime (Downtime).")]
        public UnityDowntime downtime;
        [Tooltip("The reaction (Reaction).")]
        public UnityReaction reaction;
        [Tooltip("Which parameter: a key from the list.")]
        public string key = "";
        [Tooltip("Schedule binary: the column written (0 / 1 per row), a label the model reads.")]
        public string column = "";
        [Tooltip("Lowest value (numbers; every value of a vector).")]
        public double min = 1;
        [Tooltip("Highest value (numbers; every value of a vector).")]
        public double max = 10;
        [Tooltip("A text setting (a priority expression, a request order written in place): the texts to try, one per entry. " +
                 "The Optimizer chooses among them; the Experimenter takes each scenario's text instead. " +
                 "The order of an assembly station's tasks: none, and the Optimizer looks for the best one.")]
        public List<string> texts = new List<string>();

        public string Label
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(name)) return name.Trim();
                string what = target == ParameterTarget.ScheduleSequence ? "sequence" : target == ParameterTarget.ScheduleBinary ? column : key;
                return (Owner ?? "?") + "." + what;
            }
        }

        /// <summary>The owner's name in the model: element / team name, downtime id (null when unset).</summary>
        public string Owner => target == ParameterTarget.Team ? team?.TeamName
                             : target == ParameterTarget.Downtime ? downtime?.ConfigId
                             : target == ParameterTarget.Reaction ? (reaction != null ? reaction.ConfigId : null)
                             : element != null ? element.name : null;

        private ParameterScope Scope => target == ParameterTarget.Team ? ParameterScope.Team
                                      : target == ParameterTarget.Downtime ? ParameterScope.Downtime
                                      : target == ParameterTarget.Reaction ? ParameterScope.Reaction : ParameterScope.Element;

        /// <summary>What the owner offers (the editor's list), from its own config; empty for schedule targets.</summary>
        public IReadOnlyList<ParameterInfo> Options()
        {
            switch (target)
            {
                case ParameterTarget.Element:
                    return element != null ? ModelParameterCatalog.ForElement(SceneExtractor.ExtractElement(element)) : new List<ParameterInfo>();
                case ParameterTarget.Team:
                    return team != null ? ModelParameterCatalog.ForTeam(UnityResourceTeamExtractor.Extract(team, team.TeamName)) : new List<ParameterInfo>();
                case ParameterTarget.Downtime:
                    return downtime != null ? ModelParameterCatalog.ForDowntime(downtime.ToConfig(se => se != null ? se.name : null, SimCalendar.Default, t => t != null ? t.name : null))
                                            : new List<ParameterInfo>();
                case ParameterTarget.Reaction:
                    return reaction != null ? ModelParameterCatalog.ForReaction(reaction.ToConfig(se => se != null ? se.name : null))
                                            : new List<ParameterInfo>();
            }
            return new List<ParameterInfo>();
        }

        /// <summary>What the owner offers beside other parameters: with one of them the type of a distribution of the same owner,
        /// also the keys of the types that the owner does not have now (<see cref="DistributionKeys"/>).</summary>
        /// <param name="typesOf">The types that such a parameter takes (null: any).</param>
        public IReadOnlyList<ParameterInfo> Options(IEnumerable<ParameterSpec> beside, Func<ParameterSpec, IEnumerable<string>> typesOf = null)
        {
            var offered = Options();
            var types = (beside ?? new ParameterSpec[0]).Where(p => p != null && VariesATypeOf(p)).ToList();
            if (types.Count == 0) return offered;
            var alone = OwnerAlone();
            if (alone == null) return offered;
            var all = new List<ParameterInfo>(offered);
            foreach (var p in types)
                if (ModelParameterCatalog.IsDistributionType(alone, Scope, Owner, p.key))
                    all.AddRange(DistributionKeys.InfosOf(alone, Scope, Owner, p.key, typesOf?.Invoke(p) ?? ParameterSchema.SamplerTypes));
            return all;
        }

        private bool VariesATypeOf(ParameterSpec other)
            => other.target == target && other.Owner != null && other.Owner == Owner && (other.key ?? "").EndsWith(".strategyType", StringComparison.Ordinal);

        // a model with this parameter's owner and nothing else, as Options reads it
        private SimulationConfig OwnerAlone()
        {
            var config = new SimulationConfig();
            if (target == ParameterTarget.Element && element != null) config.Elements.Add(SceneExtractor.ExtractElement(element));
            else if (target == ParameterTarget.Team && team != null) config.ResourceTeams.Add(UnityResourceTeamExtractor.Extract(team, team.TeamName));
            else if (target == ParameterTarget.Downtime && downtime != null)
                config.Downtimes.Add(downtime.ToConfig(se => se != null ? se.name : null, SimCalendar.Default, t => t != null ? t.name : null));
            else return null;
            return config;
        }

        /// <summary>True when the parameter is the type of a distribution (<c>delayStrategy.strategyType</c>).</summary>
        public bool IsDistributionType(SimulationConfig config)
            => (target == ParameterTarget.Element || target == ParameterTarget.Team || target == ParameterTarget.Downtime) && Owner != null
               && ModelParameterCatalog.IsDistributionType(config, Scope, Owner, key);

        /// <summary>The catalog entry of this parameter, or null.</summary>
        public ParameterInfo Info()
        {
            foreach (var p in Options()) if (p.Key == key) return p;
            return null;
        }

        /// <summary>The model parameter over <paramref name="config"/> (the extracted scene). Throws when incomplete. A text
        /// setting is a choice among <see cref="texts"/>.</summary>
        /// <param name="beside">The parameters varied with it: beside the type of its distribution, a key that the model does not
        /// hold yet is accepted.</param>
        /// <param name="sample">A value of it (a list's gives its length).</param>
        public ModelParameter ToModelParameter(SimulationConfig config, IEnumerable<ParameterSpec> beside = null, string sample = null)
            => ToModelParameter(config, min, max, beside, sample);

        /// <summary>The order of the tasks of an assembly station, without orders to choose among: the search looks for the best one.</summary>
        public bool LooksForAnOrder => target == ParameterTarget.Element && key == TaskOrderParameter.Key && !(texts ?? new List<string>()).Any(t => !string.IsNullOrWhiteSpace(t));

        /// <summary>True when the parameter is a text setting of <paramref name="config"/> (varied by texts, never by a
        /// range: <see cref="TextSettingParameter.Applies"/>).</summary>
        public bool IsText(SimulationConfig config)
            => (target == ParameterTarget.Element || target == ParameterTarget.Team || target == ParameterTarget.Downtime
                || target == ParameterTarget.Reaction) && Owner != null && !string.IsNullOrEmpty(key)
               && TextSettingParameter.Applies(config, Scope, Owner, key);

        /// <summary>A text setting varied over <paramref name="values"/> (the Experimenter: its scenarios' texts; the
        /// Optimizer: <see cref="texts"/>).</summary>
        public ModelParameter ToTextParameter(SimulationConfig config, IEnumerable<string> values)
        {
            if (!IsText(config) && !IsDistributionType(config)) throw new InvalidOperationException($"Parameter '{Label}': '{key}' is not a text setting.");
            var list = new List<string>(values ?? new string[0]);
            if (list.Count == 0) throw new InvalidOperationException($"Parameter '{Label}': a text setting needs the texts to try.");
            return new TextSettingParameter(Scope, Owner, key, list, Label);
        }

        /// <summary>The same with another range (the Experimenter: the scenarios' values).</summary>
        public ModelParameter ToModelParameter(SimulationConfig config, double min, double max, IEnumerable<ParameterSpec> beside = null, string sample = null)
        {
            switch (target)
            {
                case ParameterTarget.Element:
                case ParameterTarget.Team:
                case ParameterTarget.Downtime:
                case ParameterTarget.Reaction:
                    if (Owner == null) throw new InvalidOperationException($"Parameter '{Label}': choose the {target.ToString().ToLowerInvariant()}.");
                    if (string.IsNullOrEmpty(key)) throw new InvalidOperationException($"Parameter '{Label}': choose which parameter.");
                    if (LooksForAnOrder)
                    {
                        try { return new TaskOrderParameter(config, Owner, Label); }
                        catch (Exception e) when (e is ArgumentException || e is FormatException) { throw new InvalidOperationException($"Parameter '{Label}': {e.Message}"); }
                    }
                    if (IsText(config)) return ToTextParameter(config, texts);
                    try
                    {
                        // the Optimizer's types to try, if given: else it searches every one
                        if (IsDistributionType(config) && texts.Any(t => !string.IsNullOrWhiteSpace(t)))
                            return texts.Any(t => (t ?? "").Trim() == "Expression") ? ToTextParameter(config, texts.Where(t => !string.IsNullOrWhiteSpace(t)))
                                   : (ModelParameter)new OptionsParameter(ConfigParameter.Of(config, Scope, Owner, key, name: Label), texts);
                        if (DistributionKeys.TypeKeyOf(config, Scope, Owner, key) is string type && (beside ?? new ParameterSpec[0]).Any(p => p != null && VariesATypeOf(p) && p.key == type))
                            return DistributionKeys.Parameter(config, Scope, Owner, key, sample, min, max, Label);
                        return ConfigParameter.Of(config, Scope, Owner, key, min, max, Label);
                    }
                    catch (ArgumentException e) { throw new InvalidOperationException($"Parameter '{Label}': {e.Message}"); }
                case ParameterTarget.ScheduleSequence:
                case ParameterTarget.ScheduleBinary:
                {
                    if (element == null) throw new InvalidOperationException($"Parameter '{Label}': choose a source with a schedule table.");
                    var ec = config.Elements.Find(e => e.Name == element.name);
                    int rows = ModelParameterCatalog.ScheduleRows(ec);
                    if (rows == 0) throw new InvalidOperationException($"Parameter '{Label}': '{element.name}' has no schedule table.");
                    if (target == ParameterTarget.ScheduleSequence) return new ScheduleSequenceParameter(element.name, rows, null, Label);
                    if (string.IsNullOrWhiteSpace(column)) throw new InvalidOperationException($"Parameter '{Label}': name the column.");
                    return new ScheduleBinaryParameter(element.name, column.Trim(), rows, Label);
                }
            }
            throw new InvalidOperationException($"Parameter '{Label}': unknown target.");
        }
    }

    /// <summary>An observed value of the runs (Optimizer, Experimenter): a statistic of an element, a team or a list.</summary>
    [Serializable]
    public class MetricSpec
    {
        [Tooltip("Name of the metric, as the results show it (Pick 1, Mean wait). In a formula, such as the fitness of an Optimizer, it is written with _ for anything that is not a letter or a digit: Pick_1.")]
        public string name = "throughput";
        public MetricScope scope = MetricScope.Element;
        public SElement element;
        public UnityResourceTeam team;
        public UnitySimList list;
        public UnityReaction reaction;
        [Tooltip("The downtime (Downtime): its stops, downtime total and, with a repair crew, repairs and repair waits / times.")]
        public UnityDowntime downtime;
        [Tooltip("The statistic (from the list; state:NAME = share of time in a state; member:NAME = a public number of the engine element).")]
        public string statistic = "input";

        public ModelMetric ToModelMetric()
        {
            string target = scope == MetricScope.Model ? "model" : scope == MetricScope.Traffic ? "traffic"
                          : scope == MetricScope.Element ? element?.name : scope == MetricScope.Team ? team?.TeamName
                          : scope == MetricScope.Reaction ? (reaction != null ? reaction.ConfigId : null)
                          : scope == MetricScope.Downtime ? downtime?.ConfigId : list?.ListName;
            if (string.IsNullOrEmpty(target)) throw new InvalidOperationException($"Metric '{name}': choose the {scope.ToString().ToLowerInvariant()}.");
            return new ModelMetric(name, scope, target, statistic);
        }

        public static IReadOnlyList<string> StatisticsOf(MetricScope scope)
            => scope == MetricScope.Element ? MetricCatalog.ElementStatistics
             : scope == MetricScope.Team ? MetricCatalog.TeamStatistics
             : scope == MetricScope.Model ? MetricCatalog.ModelStatistics
             : scope == MetricScope.Reaction ? MetricCatalog.ReactionStatistics
             : scope == MetricScope.Downtime ? MetricCatalog.DowntimeStatistics
             : scope == MetricScope.Traffic ? MetricCatalog.TrafficStatistics : MetricCatalog.ListStatistics;
    }

    /// <summary>
    /// The settings of an optimisation algorithm, shown in the Optimizer's inspector. <b>Plug-in point:</b> a new
    /// algorithm (an own metaheuristic, an adapter to a library) is a subclass that creates its
    /// <see cref="IOptimizationAlgorithm"/> — the inspector lists every subclass, nothing else to register.
    /// </summary>
    [Serializable]
    public abstract class AlgorithmSettings
    {
        public abstract string DisplayName { get; }
        public abstract IOptimizationAlgorithm Create();
        /// <summary>When to choose it, in a line under its name in the inspector (empty: nothing is said).</summary>
        public virtual string GoodFor => "";

        /// <summary>The settings as name → value (reports).</summary>
        public Dictionary<string, string> Describe()
        {
            var d = new Dictionary<string, string> { ["Algorithm"] = DisplayName };
            foreach (var f in GetType().GetFields())
                d[f.Name] = Convert.ToString(f.GetValue(this), System.Globalization.CultureInfo.InvariantCulture);
            return d;
        }
    }

    [Serializable]
    public class GeneticAlgorithmSettings : AlgorithmSettings
    {
        [Min(2)] public int populationSize = 30;
        [Min(1)] public int generations = 50;
        [Range(0, 1)] public float crossoverRate = 0.9f;
        [Range(0, 1)] public float mutationRate = 0.15f;
        [Tooltip("Best candidates copied unchanged to the next generation.")]
        [Min(0)] public int elites = 2;
        [Min(1)] public int tournamentSize = 3;

        public override string DisplayName => "Genetic algorithm";
        public override string GoodFor => "Several parameters of any kind. A good first choice.";
        public override IOptimizationAlgorithm Create() => new GeneticOptimizer
        {
            PopulationSize = populationSize, Generations = generations, CrossoverRate = crossoverRate,
            MutationRate = mutationRate, Elites = elites, TournamentSize = tournamentSize,
        };
    }

    [Serializable]
    public class RandomSearchSettings : AlgorithmSettings
    {
        [Tooltip("Candidates to evaluate.")]
        [Min(1)] public int samples = 100;
        [Tooltip("Candidates per iteration (progress points).")]
        [Min(1)] public int batchSize = 10;

        public override string DisplayName => "Random search";
        public override string GoodFor => "A baseline: another algorithm should find something better.";
        public override IOptimizationAlgorithm Create() => new RandomSearch { Samples = samples, BatchSize = batchSize };
    }

    [Serializable]
    public class SimulatedAnnealingSettings : AlgorithmSettings
    {
        [Tooltip("Steps of the search: each one tries some neighbours of where it is and moves to the best of them.")]
        [Min(1)] public int steps = 60;
        [Tooltip("Neighbours tried in each step, simulated at once.")]
        [Min(1)] public int neighbours = 8;
        [Tooltip("How easily it accepts a worse candidate at the beginning, to leave a local optimum (a share of the spread of the first ones). 0 = never.")]
        [Range(0, 1)] public float startTemperature = 0.3f;

        public override string DisplayName => "Simulated annealing";
        public override string GoodFor => "Improves one solution by small steps, with fewer runs than a population.";
        public override IOptimizationAlgorithm Create() => new SimulatedAnnealing { Steps = steps, Neighbours = neighbours, StartTemperature = startTemperature };
    }

    [Serializable]
    public class EveryCombinationSettings : AlgorithmSettings
    {
        [Tooltip("Values tried of each real number, spread over its range (whole numbers and options: all of them).")]
        [Min(2)] public int realValues = 5;
        [Tooltip("Candidates per iteration (progress points).")]
        [Min(1)] public int batchSize = 20;

        public override string DisplayName => "Every combination";
        public override string GoodFor => "Tries them all, sure of the best: for a few whole numbers or options.";
        public override IOptimizationAlgorithm Create() => new EveryCombination { RealValues = realValues, BatchSize = batchSize };
    }

    [Serializable]
    public class TabuSearchSettings : AlgorithmSettings
    {
        [Tooltip("Steps of the search: each one tries some neighbours of where it is and moves to the best of them, even when it is worse.")]
        [Min(1)] public int steps = 60;
        [Tooltip("Neighbours tried in each step, simulated at once.")]
        [Min(1)] public int neighbours = 10;
        [Tooltip("Steps during which a parameter cannot go back to the value it left, unless that gives the best candidate so far.")]
        [Min(0)] public int memory = 8;

        public override string DisplayName => "Tabu search";
        public override string GoodFor => "Whole numbers, options and orders, where others stop at a solution that is only good nearby.";
        public override IOptimizationAlgorithm Create() => new TabuSearch { Steps = steps, Neighbours = neighbours, Memory = memory };
    }

    [Serializable]
    public class DifferentialEvolutionSettings : AlgorithmSettings
    {
        [Tooltip("Candidates in the population.")]
        [Min(4)] public int populationSize = 24;
        [Min(1)] public int generations = 40;
        [Tooltip("How much of the difference between two candidates a new one moves: more explores, less refines.")]
        [Range(0.1f, 1)] public float stepSize = 0.6f;
        [Tooltip("Probability that each value of a new candidate comes from the mix of others.")]
        [Range(0, 1)] public float crossoverRate = 0.9f;

        public override string DisplayName => "Differential evolution";
        public override string GoodFor => "Several times, speeds or other real numbers, or whole numbers with a wide range.";
        public override IOptimizationAlgorithm Create() => new DifferentialEvolution
        {
            PopulationSize = populationSize, Generations = generations, StepSize = stepSize, CrossoverRate = crossoverRate,
        };
    }

    [Serializable]
    public class BayesianOptimizationSettings : AlgorithmSettings
    {
        [Tooltip("Candidates to simulate.")]
        [Min(1)] public int candidates = 60;
        [Tooltip("Random candidates it starts to learn from.")]
        [Min(1)] public int firstCandidates = 12;
        [Tooltip("Candidates chosen and simulated at once: more use the processor better, fewer choose with more knowledge.")]
        [Min(1)] public int batchSize = 4;

        public override string DisplayName => "Bayesian optimisation";
        public override string GoodFor => "Runs that take long and few parameters: it learns from each candidate which one to try next. It simulates a few at a time (Batch Size), so with quick runs it takes longer than the others.";
        public override IOptimizationAlgorithm Create() => new BayesianOptimizer { Candidates = candidates, FirstCandidates = firstCandidates, BatchSize = batchSize };
    }
}
