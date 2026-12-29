using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Resources;
using R = SimuLean.Serialization.SettingRole;
using L = SimuLean.Serialization.LogicSite;
using F = SimuLean.Serialization.LogicForm;

namespace SimuLean.Serialization
{
    // =========================================================================
    //  The typed settings of each element type. Every field is one setting; its path is the field name with the
    //  first letter in lower case (SettingsPaths). Each field's [Setting] is its one declaration for the catalog
    //  (ParameterSchema.Of): its role (a number, a yes / no or an option by its type; a text or a list declared — structural,
    //  an expression…), label, units and range. A distribution is a SamplerSettings group (its fields are the parameters).
    //  DEFAULTS: a field starts at the build's default (a Queue's capacity is 100, a use's preemption None), so a
    //  setting not given and one given at its default build the same element, and clearing a setting (null) puts its default
    //  back. A field stays NULLABLE only where "not given" means something of its own: a group whose presence switches a
    //  feature on (processBy, transportBy, setup, walkBy, outputStrategy, inputStrategy, a flat sampler), a flat sampler's
    //  distribution fields (a scene exports the chosen distribution's only), a per-task setting that takes the station's when
    //  absent (tasks[i].processBy), a size given only when the items have a model, and a text whose absence is "none" (an
    //  expression, a distribution, a table, a label to read).
    // =========================================================================

    /// <summary>
    /// The settings every element may have (its routing, admission, resource uses, place, user properties, labels and
    /// tallies), and the base of each element type's settings. <see cref="For"/> gives the settings class of a type.
    /// </summary>
    [Serializable]
    public abstract class ElementSettings : SettingsGroup
    {
        /// <summary>Its network node or travel-matrix location (<c>location</c>).</summary>
        [Setting(Role = R.Structural)] public string Location;
        /// <summary>Where carriers take its items from, when it is not where they are brought (a conveyor's far end); absent =
        /// its location.</summary>
        [Setting(Role = R.Structural)] public string PickupLocation;
        /// <summary>The nodes where its walking operators work.</summary>
        [Setting(Role = R.Structural)] public List<string> WorkNodes;
        /// <summary>User properties (<c>properties[i]</c>, <see cref="PropertySettings"/>); each number (array) is a catalog
        /// parameter <c>properties.&lt;name&gt;</c>.</summary>
        [Setting(Role = R.Properties)] public List<PropertySettings> Properties;
        /// <summary>The parameters of its choice rules (<c>rule[i]</c>, <see cref="PropertySettings"/> records by the rule's
        /// <see cref="SimuLean.Rules.RuleParameterAttribute"/> field names): each number is a catalog parameter
        /// <c>rule.&lt;Field&gt;</c>. A missing one keeps the field's initial value; a routing and a release rule of one element
        /// share a name's value.</summary>
        [Setting(Role = R.Properties, Logic = L.None)] public List<PropertySettings> Rule;
        /// <summary>The rules this element used before a study set another, or none: their parameters in <see cref="Rule"/> are
        /// passed over by the one it uses now. A study says it here by itself; absent = every parameter is of its own rules, and
        /// one they do not have is an error.</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public List<string> RuleParametersOf;
        /// <summary>Labels set on the items that enter / leave it (<c>name = expression</c> records).</summary>
        [Setting(Role = R.Structural, Logic = L.Labels, Form = F.Assignments, Context = "label")] public List<string> EntryLabels, ExitLabels;
        /// <summary>Values recorded per entering item (<c>name = expression</c> records) and the label that splits them.</summary>
        [Setting(Role = R.Structural)] public List<string> Tallies;
        /// <summary>The item label that splits the tallies (one statistic per value; empty = none).</summary>
        [Setting(Role = R.Structural)] public string TallySplit;
        /// <summary>Its routing to its next elements (absent = the element's own).</summary>
        public OutputStrategySettings OutputStrategy;
        /// <summary>Its admission of items (absent = the element's own).</summary>
        public InputStrategySettings InputStrategy;
        /// <summary>The resources of its process (stations).</summary>
        public ProcessUseSettings ProcessBy;
        /// <summary>The carriers of its items to its next elements.</summary>
        public TransportUseSettings TransportBy;
        /// <summary>Its items walk by themselves to its next elements.</summary>
        public WalkSettings WalkBy;
        /// <summary>A station's setup before its process.</summary>
        public SetupSettings Setup;
        /// <summary>A job starts only when a place at its next destination can be reserved.</summary>
        [Setting("Reserve room downstream before a job", Logic = L.Resources)] public bool ReserveExit;
        /// <summary>A list puller's max wait for an entry (a number or an expression).</summary>
        [Setting(Role = R.Expression, Units = "time", Logic = L.Wait, Context = "maxWait", LogicDefaultValue = "0")] public string PullMaxWait;
        /// <summary>A list puller's pulls under way at once (matched, not arrived yet: a carrier on its way, a storage
        /// retrieving); ≥ 1, each needs a free place. 1 = one at a time (the default).</summary>
        [Setting(Logic = L.None)] public int PullsInTransit = 1;

        // the group of each shared setting: a type declares only the groups it has ([SettingGroupsOf])
        private static readonly Dictionary<string, SettingGroups> groupOf = new Dictionary<string, SettingGroups>(StringComparer.Ordinal)
        {
            [nameof(OutputStrategy)] = SettingGroups.Routing, [nameof(InputStrategy)] = SettingGroups.Admission,
            [nameof(TransportBy)] = SettingGroups.Transport, [nameof(WalkBy)] = SettingGroups.Walk, [nameof(PullMaxWait)] = SettingGroups.Pull,
            [nameof(PullsInTransit)] = SettingGroups.Pull,
            [nameof(ProcessBy)] = SettingGroups.Process, [nameof(Setup)] = SettingGroups.Setup, [nameof(ReserveExit)] = SettingGroups.ReserveExit,
        };

        /// <summary>The groups of shared settings a settings type has (<see cref="SettingGroupsOfAttribute"/>; none given =
        /// <see cref="SettingGroups.Flow"/>; the base class itself has every group).</summary>
        public static SettingGroups GroupsOf(Type settingsType)
        {
            if (settingsType == null || settingsType == typeof(ElementSettings)) return SettingGroups.All;
            var a = (SettingGroupsOfAttribute)Attribute.GetCustomAttribute(settingsType, typeof(SettingGroupsOfAttribute));
            return a?.Groups ?? SettingGroups.Flow;
        }

        /// <summary>True when <paramref name="settingsType"/> has the shared setting <paramref name="fieldName"/> (a field
        /// of another class, or one of no group, always).</summary>
        public static bool Offers(Type settingsType, string fieldName)
            => !groupOf.TryGetValue(fieldName, out var g) || (GroupsOf(settingsType) & g) != 0;

        /// <summary>The path keys of the shared groups a settings type has (for an error that lists them).</summary>
        public static IEnumerable<string> GroupKeys(Type settingsType)
        {
            foreach (var kv in groupOf)
                if (Offers(settingsType, kv.Key)) yield return SettingsPaths.KeyOf(kv.Key);
        }

        /// <summary>True when <paramref name="key"/> is a shared group's key that <paramref name="settingsType"/> does not have.</summary>
        public static bool IsMissingGroup(Type settingsType, string key)
        {
            foreach (var kv in groupOf)
                if (SettingsPaths.KeyOf(kv.Key) == key) return !Offers(settingsType, kv.Key);
            return false;
        }

        /// <summary>What the attributes cannot say for this type (a choice with other options than the shared field's):
        /// changes the generated schema. Default: nothing.</summary>
        protected internal virtual void Refine(ISettingsSchema schema) { }

        // ── the settings class of each type ──────────────────────────────

        private static readonly Dictionary<string, Type> types = new Dictionary<string, Type>(StringComparer.Ordinal)
        {
            ["Source"] = typeof(SourceSettings),
            ["Queue"] = typeof(QueueSettings),
            ["LengthLimitedQueue"] = typeof(LengthLimitedQueueSettings),
            ["Stacker"] = typeof(StackerSettings),
            ["MultiServer"] = typeof(MultiServerSettings),
            ["Delay"] = typeof(DelaySettings),
            ["Transfer"] = typeof(TransferSettings),
            ["Agenda"] = typeof(AgendaSettings),
            ["Combiner"] = typeof(CombinerSettings),
            ["Sink"] = typeof(SinkSettings),
            ["Separator"] = typeof(SeparatorSettings),
            ["LineSideUnpacker"] = typeof(LineSideUnpackerSettings),
            ["PickFace"] = typeof(PickFaceSettings),
            ["BaseStockReplenisher"] = typeof(ReplenisherSettings),
            ["MilkRun"] = typeof(MilkRunSettings),
            ["CallOffPoint"] = typeof(CallOffPointSettings),
            ["PacedLine"] = typeof(PacedLineSettings),
            ["ResequencingBuffer"] = typeof(ResequencingBufferSettings),
            ["SequencingStation"] = typeof(SequencingStationSettings),
            ["StorageSystem"] = typeof(StorageSystemSettings),
            ["PickingStation"] = typeof(PickingStationSettings),
            ["AssemblyStation"] = typeof(AssemblyStationSettings),
            ["ErectionDock"] = typeof(ErectionDockSettings),
        };

        /// <summary>The settings class of an element type (the core's or an engine module's), null for a type the engine does
        /// not know.</summary>
        public static Type TypeFor(string typeName)
            => typeName == null ? null : types.TryGetValue(typeName, out var t) ? t : EngineModules.SettingsTypeFor(typeName);

        /// <summary>New, empty settings of an element type (null for a type the engine does not know).</summary>
        public static ElementSettings For(string typeName)
        {
            var t = TypeFor(typeName);
            return t == null ? null : (ElementSettings)Activator.CreateInstance(t);
        }

        /// <summary>Every element type name with typed settings: the core's, then the engine modules'.</summary>
        public static IEnumerable<string> TypeNames => types.Keys.Concat(EngineModules.TypeNames);

        /// <summary>The core's element type names (the ones a module cannot redeclare).</summary>
        internal static IEnumerable<string> CoreTypeNames => types.Keys;
    }

    /// <summary>The groups of shared settings (on <see cref="ElementSettings"/>) an element type may have:
    /// writing a group the type does not have fails, naming the ones it has (a Sink has no <c>processBy</c>).</summary>
    [Flags]
    public enum SettingGroups
    {
        None = 0,
        /// <summary><c>outputStrategy</c>: the routing to its next elements.</summary>
        Routing = 1,
        /// <summary><c>inputStrategy</c>: the admission of items.</summary>
        Admission = 2,
        /// <summary><c>transportBy</c>: the carriers of its items (or, for a milk run, its train).</summary>
        Transport = 4,
        /// <summary><c>walkBy</c>: its items walk by themselves to the next elements.</summary>
        Walk = 8,
        /// <summary><c>pullMaxWait</c>, <c>pullsInTransit</c>: the max wait of its pull from a list and its pulls under way.</summary>
        Pull = 16,
        /// <summary><c>processBy</c>: the resources of its process (stations).</summary>
        Process = 32,
        /// <summary><c>setup</c>: a setup before its process.</summary>
        Setup = 64,
        /// <summary><c>reserveExit</c>: a job starts only when a place downstream is reserved (job stations, the Delay; a storage's retrieval).</summary>
        ReserveExit = 128,
        /// <summary>An element items flow through: routing, admission, transport, walking, pull.</summary>
        Flow = Routing | Admission | Transport | Walk | Pull,
        /// <summary>Every group.</summary>
        All = Flow | Process | Setup | ReserveExit,
    }

    /// <summary>The groups of shared settings an element type has (<see cref="SettingGroups"/>; absent = <see cref="SettingGroups.Flow"/>).</summary>
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class SettingGroupsOfAttribute : Attribute
    {
        /// <summary>The groups the settings class has.</summary>
        public SettingGroupsOfAttribute(SettingGroups groups) { Groups = groups; }
        /// <summary>The groups.</summary>
        public SettingGroups Groups { get; }
    }

    // ── shared groups ────────────────────────────────────────────────────

    /// <summary>The kind of a user property's value.</summary>
    public enum PropertyValueKind
    {
        /// <summary>A number (<see cref="PropertySettings.Value"/>).</summary>
        Number,
        /// <summary>A text (<see cref="PropertySettings.Text"/>).</summary>
        Text,
        /// <summary>Another element, by name (<see cref="PropertySettings.Text"/>), resolved when the model is built.</summary>
        Reference,
        /// <summary>Numbers (<see cref="PropertySettings.Numbers"/>).</summary>
        Numbers,
        /// <summary>Texts (<see cref="PropertySettings.Texts"/>).</summary>
        Texts,
    }

    /// <summary>A user property of an element (<c>properties[i]</c>):
    /// its name, kind and value. Its fields are not catalog keys of their own: a number (array) is the parameter
    /// <c>properties.&lt;name&gt;</c> (<see cref="SettingRole.Properties"/>).</summary>
    [Serializable]
    public sealed class PropertySettings : SettingsGroup
    {
        /// <summary>The property's name (read as <c>element.name</c> in expressions).</summary>
        [Setting(Role = R.Structural)] public string Name;
        /// <summary>What its value is.</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public PropertyValueKind Kind = PropertyValueKind.Number;
        /// <summary>A number's value.</summary>
        [Setting(Role = R.Structural)] public double Value;
        /// <summary>A text's value, or the name of the referenced element.</summary>
        [Setting(Role = R.Structural)] public string Text;
        /// <summary>The values of Numbers / Texts.</summary>
        [Setting(Role = R.Structural)] public double[] Numbers;
        /// <summary>The values of a texts property.</summary>
        [Setting(Role = R.Structural)] public List<string> Texts;

        /// <summary>A number property.</summary>
        public static PropertySettings Number(string name, double value) => new PropertySettings { Name = name, Kind = PropertyValueKind.Number, Value = value };
        /// <summary>A text property.</summary>
        public static PropertySettings OfText(string name, string text) => new PropertySettings { Name = name, Kind = PropertyValueKind.Text, Text = text ?? "" };
        /// <summary>A reference to the element named <paramref name="target"/>.</summary>
        public static PropertySettings Reference(string name, string target) => new PropertySettings { Name = name, Kind = PropertyValueKind.Reference, Text = target ?? "" };
        /// <summary>A number array property.</summary>
        public static PropertySettings OfNumbers(string name, params double[] values) => new PropertySettings { Name = name, Kind = PropertyValueKind.Numbers, Numbers = values ?? new double[0] };
        /// <summary>A text array property.</summary>
        public static PropertySettings OfTexts(string name, params string[] values) => new PropertySettings { Name = name, Kind = PropertyValueKind.Texts, Texts = new List<string>(values ?? new string[0]) };
    }

    /// <summary>A distribution: its type (<see cref="StrategyType"/>; absent = Constant) and the chosen distribution's
    /// own fields (the others absent; an absent field takes the distribution's default). Every random time or quantity of a
    /// model is one: a station's service time (<c>delayStrategy</c>), a source's <c>interArrivalDistribution</c>, a setup's
    /// <c>setup.time</c>, a task's <c>tasks[i].duration</c>, a leg's <c>legs[i].time</c>… (null = none, or the element's
    /// default). Each distribution field is a catalog parameter at its path (<c>setup.time.uniformMax</c>). The sampler is built
    /// with its own random stream (<c>ElementBuildHelpers.BuildRandomProcess</c>). A text <c>Type~p1~p2</c> written to
    /// it (a study level, <c>simulean_set</c>) is read as the distribution (<see cref="Parse"/>: every parameter required).</summary>
    [Serializable]
    public sealed class SamplerSettings : SettingsGroup
    {
        /// <summary>The distribution: one of <see cref="SimuLean.Optimization.ParameterSchema.SamplerTypes"/> or Expression.</summary>
        [Setting(Role = R.SamplerType, Logic = L.None)] public string StrategyType;
        /// <summary>Value.</summary>
        [Setting("Value")] public double? ConstantValue;
        /// <summary>Uniform min.</summary>
        [Setting("Uniform min")] public double? UniformMin;
        /// <summary>Uniform max.</summary>
        [Setting("Uniform max")] public double? UniformMax;
        /// <summary>Normal mean.</summary>
        [Setting("Normal mean")] public double? NormalMean;
        /// <summary>Normal std dev.</summary>
        [Setting("Normal std dev", Min = 0)] public double? NormalStdDev;
        /// <summary>Exponential rate (1/time).</summary>
        [Setting("Exponential rate", Units = "1/time")] public double? ExponentialRate;
        /// <summary>ExponentialMean: the exponential distribution given by its mean (1 / rate; MTBF / MTTR data).</summary>
        [Setting("Exponential mean", Min = 0)] public double? ExponentialMean;
        /// <summary>Triangular min.</summary>
        [Setting("Triangular min")] public double? TriangularMin;
        /// <summary>Triangular mode.</summary>
        [Setting("Triangular mode")] public double? TriangularMode;
        /// <summary>Triangular max.</summary>
        [Setting("Triangular max")] public double? TriangularMax;
        /// <summary>Gamma shape.</summary>
        [Setting("Gamma shape")] public double? GammaShape;
        /// <summary>Gamma scale.</summary>
        [Setting("Gamma scale")] public double? GammaScale;
        /// <summary>Weibull shape.</summary>
        [Setting("Weibull shape")] public double? WeibullShape;
        /// <summary>Weibull scale.</summary>
        [Setting("Weibull scale")] public double? WeibullScale;
        /// <summary>LogNormal mu.</summary>
        [Setting("LogNormal mu")] public double? LogNormalMu;
        /// <summary>LogNormal sigma.</summary>
        [Setting("LogNormal sigma")] public double? LogNormalSigma;
        /// <summary>Beta: the shape parameters alpha and beta and the range (min, max).</summary>
        public double? BetaAlpha, BetaBeta, BetaMin, BetaMax;
        /// <summary>Poisson lambda.</summary>
        [Setting("Poisson lambda")] public double? PoissonLambda;
        /// <summary>Binomial p.</summary>
        [Setting("Binomial p", Min = 0, Max = 1)] public double? BinomialP;
        /// <summary>The integer parameters: the degrees of freedom of a chi-square, Student t or F distribution, the binomial n and the discrete uniform range.</summary>
        public int? ChiSquareDf, StudentTDf, FDistD1, FDistD2, BinomialN, DiscreteUniformMin, DiscreteUniformMax;
        /// <summary>Student t: clamp the draws to non-negative values.</summary>
        public bool? StudentTClamp;
        /// <summary>A Discrete distribution's values (any numbers), each drawn with its weight.</summary>
        [Setting("Discrete values")] public double[] DiscreteValues;
        /// <summary>A Discrete distribution's weights, one per value (observed frequencies or shares; empty = equal).</summary>
        [Setting("Discrete weights", Min = 0, Logic = L.None)] public double[] DiscreteWeights;
        /// <summary>An Expression distribution's formula.</summary>
        [Setting(Role = R.Expression, Logic = L.None)] public string Expression;

        /// <summary>A constant.</summary>
        public static SamplerSettings Constant(double value) => new SamplerSettings { StrategyType = "Constant", ConstantValue = value };
        /// <summary>A uniform distribution on [min, max].</summary>
        public static SamplerSettings Uniform(double min, double max) => new SamplerSettings { StrategyType = "Uniform", UniformMin = min, UniformMax = max };
        /// <summary>An exponential distribution of this rate (mean 1 / rate).</summary>
        public static SamplerSettings Exponential(double rate) => new SamplerSettings { StrategyType = "Exponential", ExponentialRate = rate };
        /// <summary>An exponential distribution of this mean.</summary>
        public static SamplerSettings ExponentialOfMean(double mean) => new SamplerSettings { StrategyType = "ExponentialMean", ExponentialMean = mean };
        /// <summary>A triangular distribution.</summary>
        public static SamplerSettings Triangular(double min, double mode, double max)
            => new SamplerSettings { StrategyType = "Triangular", TriangularMin = min, TriangularMode = mode, TriangularMax = max };
        /// <summary>A distribution written as text <c>Type~p1~p2…</c> (<c>Uniform~1~3</c>, <c>ExponentialMean~3600</c>,
        /// <c>Expression~item.weight * 2</c>): every parameter required (<see cref="SamplerSpec.Parse"/>).</summary>
        public static SamplerSettings Parse(string spec) => SamplerSpec.Parse(spec);
        /// <summary>The distribution as text <c>Type~p1~p2…</c> (its fields in order; an absent one ends the list).</summary>
        public override string ToString() => SamplerSpec.Format(this);
    }

    /// <summary>The routing of an element (its field <c>outputStrategy</c>).</summary>
    [Serializable]
    public sealed class OutputStrategySettings : SettingsGroup
    {
        /// <summary>The rule, by name.</summary>
        [Setting(Role = R.Choice, Options = typeof(HeadlessOutputStrategyType), Logic = L.Routing, LogicDefault = "FirstAvailable")] public string StrategyType;
        /// <summary>Parameterized: the model parameter, given from code (<see cref="SimContext.ModelParameters"/>), whose text is the way to
        /// choose: <c>shortest_queue</c>, <c>round_robin</c>, <c>most_capacity</c>. For an output whose number a label holds, an Expression; for a label that names
        /// the element to go to, TowardDestination.</summary>
        [Setting(Role = R.Structural, Logic = L.Routing, LogicWhen = "strategyType=Parameterized")] public string ParameterKey;
        /// <summary>Expression: the formula giving the output.</summary>
        [Setting(Role = R.Structural, Logic = L.Routing, Form = F.Expression, Context = "routing", LogicWhen = "strategyType=Expression")] public string RoutingExpression;
        /// <summary>Probability: the weights of the outputs, in connection order (each ≥ 0; a text <c>w1|w2|…</c> written
        /// to it is read as the numbers).</summary>
        [Setting("Routing weights", Min = 0, Logic = L.Routing, LogicWhen = "strategyType=Probability")] public double[] Weights;
        /// <summary>BestScore: the score of each output (<c>out.x</c> the output, <c>item.x</c> the item); the highest wins, ties
        /// by connection order.</summary>
        [Setting(Role = R.Expression, Logic = L.Routing, Context = "score", LogicWhen = "strategyType=BestScore")] public string ScoreExpression;
        /// <summary>BestScore: when the best output is full, skip it (score only the outputs with room) or wait for it.</summary>
        [Setting(Logic = L.Routing, LogicDefault = "Skip", LogicWhen = "strategyType=BestScore|Rule")] public BestScoreFull WhenBestFull = BestScoreFull.Skip;
        /// <summary>Rule: the routing rule's type name (an <see cref="SimuLean.Rules.IRoutingRule"/> of <c>SimuLean.UserLogic</c>):
        /// it scores each output, the highest wins, ties by connection order (<see cref="WhenBestFull"/> as for
        /// BestScore).</summary>
        [Setting(Role = R.Rule, Logic = L.Routing, Form = F.Rule, LogicWhen = "strategyType=Rule")] public string Rule;
        /// <summary>TowardDestination: the item label naming the element the item is going to; it goes to the output on the
        /// shortest route there over the connections (conveyor lanes count their length).</summary>
        [Setting(Role = R.Structural, Logic = L.Routing, Form = F.Label, LogicDefault = TowardDestinationStrategy.DefaultLabel,
                 LogicWhen = "strategyType=TowardDestination")]
        public string DestinationLabel = TowardDestinationStrategy.DefaultLabel;
        /// <summary>TowardDestination: metres added to an output's route per item already on it (0 = distance only).</summary>
        [Setting("Load weight (metres per item on an output)", Units = "m", Min = 0, Logic = L.Routing, LogicWhen = "strategyType=TowardDestination",
                 OfferOnlyWhen = true)]
        public double LoadWeight;
        /// <summary>TowardDestination: only the outputs that can take the item now are candidates, and the fallback output
        /// when none on a route can (off: the item waits for the best output).</summary>
        [Setting("Only outputs with room now", Logic = L.Routing, LogicWhen = "strategyType=TowardDestination", OfferOnlyWhen = true)]
        public bool RequireRoom;
        /// <summary>TowardDestination: the output (0-based, connection order) taken when no output on a route can be used —
        /// a recirculation; −1 = none.</summary>
        [Setting("Fallback output (−1 = none)", Integer = true, Min = -1, Logic = L.Routing, LogicDefaultValue = "-1",
                 LogicWhen = "strategyType=TowardDestination", OfferOnlyWhen = true, OutputIndex = true)]
        public int FallbackOutput = -1;
    }

    /// <summary>The admission of an element (its field <c>inputStrategy</c>).</summary>
    [Serializable]
    public sealed class InputStrategySettings : SettingsGroup
    {
        /// <summary>The rule, by name.</summary>
        [Setting(Role = R.Choice, Options = typeof(HeadlessInputStrategyType), Logic = L.Admission, LogicDefaultValue = "Default")] public string StrategyType;
        /// <summary>SingleLabel admission: the label and the value an item must have.</summary>
        [Setting(Role = R.Structural, Logic = L.Admission, LogicWhen = "strategyType=SingleLabel")] public string SingleLabelName, SingleLabelValue;
        /// <summary>MultiLabel: the label / value records (<c>multiLabelPairs[i]</c>); admitted when any matches.</summary>
        [Setting(Role = R.Structural, Logic = L.Admission, LogicWhen = "strategyType=MultiLabel")] public List<LabelValueSettings> MultiLabelPairs;
        /// <summary>Condition: the expression an item must meet.</summary>
        [Setting(Role = R.Structural, Logic = L.Admission, Form = F.Expression, Context = "admission", LogicWhen = "strategyType=Condition")] public string Condition;
        /// <summary>Merge priority: the origins (element names) offered a freed place first, highest first; the others come
        /// after them in the input's own turn. Empty = none.</summary>
        [Setting(Role = R.Structural, Logic = L.Admission)] public List<string> Priority;
        /// <summary>Merge priority: after this many items in a row from origins ahead of one that waits, the waiting one takes
        /// the next place (0 = strict priority).</summary>
        [Setting("Priority: items in a row before a waiting input's turn (0 = strict)", Min = 0, Logic = L.Admission)] public int PriorityLimit;
    }

    /// <summary>A station's process resources (its field <c>processBy</c>).</summary>
    [Serializable]
    public sealed class ProcessUseSettings : SettingsGroup
    {
        /// <summary>The team (id).</summary>
        [Setting(Role = R.Structural, Logic = L.Resources)] public string Team;
        /// <summary>The resources each job needs (empty = one member of the team).</summary>
        [Setting(Logic = L.Resources)] public List<RequirementSettings> Requirements;
        /// <summary>EndOfProcess / ItemLeaves / AtElement; with AtElement the element where they come back.</summary>
        [Setting(Logic = L.Resources)] public ProcessRelease Release = ProcessRelease.EndOfProcess;
        /// <summary>AtElement release: the element where the resources are released (its name or id).</summary>
        [Setting(Role = R.Structural, Logic = L.Resources, LogicWhen = "release=AtElement")] public string ReleaseAt;
        /// <summary>The request's priority (an expression).</summary>
        [Setting(Role = R.Expression, Logic = L.Resources, Context = "priority", LogicDefaultValue = "1")] public string Priority;
        /// <summary>When the work of an item should have ended: an expression over the item and the element, in absolute model
        /// time (<c>due</c>, <c>now() + 600</c>; a missing label = no due time), read when the work is asked for. The team counts how
        /// late it ends, a planner is told it, and a request order can sort by it (<c>|dueTime</c>).</summary>
        [Setting("Due time", Role = R.Expression, Units = "time", Logic = L.Resources, Context = "dueTime")] public string DueTime;
        /// <summary>The members who do each job, by name, separated by ';' — an expression over the item and the station (a
        /// label, a table column: a job's crew taken from data). With names, the job takes exactly those members of the use's
        /// team, however many, instead of the requirements' count and filter; empty = the requirements.</summary>
        [Setting(Role = R.Expression, Logic = L.Resources, Context = "crew")] public string Crew;
        /// <summary>How a request of higher priority takes its members (<see cref="PreemptMode"/>).</summary>
        [Setting(Logic = L.Resources)] public PreemptMode Preemption = PreemptMode.None;
        /// <summary>Process resources can be preempted; default true.</summary>
        [Setting("Process resources can be preempted", Logic = L.Resources)] public bool Preemptable = true;
        /// <summary>AllAtOnce / InOrder.</summary>
        [Setting(Logic = L.Resources)] public AcquireOrder Acquire = AcquireOrder.AllAtOnce;
        /// <summary>The resources secured before the part.</summary>
        [Setting("Process resources secured before the part", Logic = L.Resources)] public bool AcquireBeforeEntry;
        /// <summary>Max wait for the resources (a number or an expression), what a job does then (Reroute: a Multi-Server's
        /// only, <see cref="MultiServerSettings.Refine"/>), and where it goes.</summary>
        [Setting(Role = R.Expression, Units = "time", Logic = L.Wait, Context = "maxWait", LogicDefaultValue = "0")] public string MaxWait;
        [Setting(Role = R.Choice, Choices = new[] { nameof(TimeoutAction.KeepWaiting), nameof(TimeoutAction.GiveUp) }, Logic = L.Wait, LogicDefaultValue = "KeepWaiting", LogicWhen = "maxWait!=|0")] public string OnTimeout;
        /// <summary>Reroute on a timeout: the element the item goes to.</summary>
        [Setting(Role = R.Structural, Logic = L.Wait, LogicWhen = "maxWait!=|0;onTimeout=Reroute")] public string TimeoutTarget;
        /// <summary>The resources' own time (absent = they are held for the process).</summary>
        [Setting("Resources' own time")] public SamplerSettings HoldFor;
    }

    /// <summary>The carriers of an element's items (its field <c>transportBy</c>).</summary>
    [Serializable]
    public sealed class TransportUseSettings : SettingsGroup
    {
        /// <summary>The resource team (by id or name).</summary>
        [Setting(Role = R.Structural, Logic = L.Resources)] public string Team;
        /// <summary>The kinds of members needed (records; absent = one member of the team).</summary>
        [Setting(Logic = L.Resources)] public List<RequirementSettings> Requirements;
        /// <summary>The priority of its requests: an expression (a number, or over the item and the element).</summary>
        [Setting(Role = R.Expression, Logic = L.Resources, Context = "priority", LogicDefaultValue = "1")] public string Priority;
        /// <summary>When the work of an item should have ended: an expression over the item and the element, in absolute model
        /// time (<c>due</c>, <c>now() + 600</c>; a missing label = no due time), read when the work is asked for. The team counts how
        /// late it ends, a planner is told it, and a request order can sort by it (<c>|dueTime</c>).</summary>
        [Setting("Due time", Role = R.Expression, Units = "time", Logic = L.Resources, Context = "dueTime")] public string DueTime;
        /// <summary>How much of its carrier an item takes, in the unit of the team's <c>capacity</c> (boxes, kilos): an expression
        /// over the item and the element, above 0; empty, or a missing label, = 1.</summary>
        [Setting("Load size", Role = R.Expression, Logic = L.Resources, Context = "loadSize", LogicDefaultValue = "1")] public string LoadSize;
        /// <summary>When the destination takes an item from: an expression over the item and the element, in absolute model time (a
        /// missing label = at any time). A carrier that comes earlier waits there; one that comes after the due time delivers, late.</summary>
        [Setting("Not before", Role = R.Expression, Units = "time", Logic = L.Resources, Context = "notBefore")] public string NotBefore;
        /// <summary>How a request of higher priority takes its members (<see cref="PreemptMode"/>).</summary>
        [Setting(Logic = L.Resources)] public PreemptMode Preemption = PreemptMode.None;
        /// <summary>Carriers can be preempted; default true.</summary>
        [Setting("Carriers can be preempted", Logic = L.Resources)] public bool Preemptable = true;
        /// <summary>When a carrier is released: AtDelivery, or WhenItemLeaves — kept with its load while it is in a next
        /// element that carries it on with the same team, then carrying it on with no new request.</summary>
        [Setting(Logic = L.Resources)] public TransportRelease Release = TransportRelease.AtDelivery;
        /// <summary>The times of a move (absent: the carriers' own load / unload time; the travel by the team's travel model).</summary>
        [Setting("Load time")] public SamplerSettings LoadTime;
        /// <summary>Travel time.</summary>
        [Setting("Travel time")] public SamplerSettings TravelTime;
        /// <summary>Unload time.</summary>
        [Setting("Unload time")] public SamplerSettings UnloadTime;
    }

    /// <summary>One kind of resource a job needs (<c>...requirements[i]</c>, a record
    /// <c>count#query#label#team</c>): how many members, which (a list query over the members, e.g. <c>skill == welding</c>;
    /// empty = any), a label for lists and reports, and the team they come from (its id; empty = the use's team).</summary>
    [Serializable]
    public sealed class RequirementSettings : SettingsGroup
    {
        /// <summary>Members required; default 1.</summary>
        [Setting("Members required", Min = 1, Logic = L.Resources)] public int Count = 1;
        /// <summary>Which members (a query over their fields and properties), the label the item gets with them, and their team (absent = the use's).</summary>
        [Setting(Role = R.Structural, Logic = L.Resources)] public string Query, Label, Team;

        /// <summary>A record of the given values.</summary>
        public static RequirementSettings Of(int count, string query = "", string label = "", string team = null)
            => new RequirementSettings { Count = count, Query = query, Label = label, Team = string.IsNullOrEmpty(team) ? null : team };
    }

    /// <summary>The resource settings of one assembly task (<c>tasks[i].processBy</c>): each one not
    /// given is the station's (its <c>processBy</c>).</summary>
    [Serializable]
    public sealed class TaskUseSettings : SettingsGroup
    {
        /// <summary>The team of the task's use (empty = the station's process team, else its first requirement's).</summary>
        [Setting(Role = R.Structural, Logic = L.Resources)] public string Team;
        /// <summary>The task's own requirements (none = the station's).</summary>
        [Setting(Logic = L.Resources)] public List<RequirementSettings> Requirements;
        /// <summary>The request's priority (an expression) and preemption mode, whether its members can be taken, the order of
        /// several requirements, the max wait and its action (KeepWaiting / GiveUp).</summary>
        [Setting(Role = R.Expression, Logic = L.Resources, Context = "priority", LogicDefaultValue = "1")] public string Priority;
        /// <summary>How a request of higher priority takes its members (<see cref="PreemptMode"/>).</summary>
        [Setting(Logic = L.Resources)] public PreemptMode? Preemption;
        /// <summary>Task: members can be preempted.</summary>
        [Setting("Task: members can be preempted", Logic = L.Resources)] public bool? Preemptable;
        /// <summary>How the members are acquired (<see cref="AcquireOrder"/>).</summary>
        [Setting(Logic = L.Resources)] public AcquireOrder? Acquire;
        /// <summary>The longest wait for the resources: a number or an expression (absent = no limit).</summary>
        [Setting(Role = R.Expression, Units = "time", Logic = L.Wait, Context = "maxWait", LogicDefaultValue = "0")] public string MaxWait;
        [Setting(Role = R.Choice, Choices = new[] { nameof(TimeoutAction.KeepWaiting), nameof(TimeoutAction.GiveUp) }, Logic = L.Wait, LogicDefaultValue = "KeepWaiting", LogicWhen = "maxWait!=|0")] public string OnTimeout;

        /// <summary>True when the task sets anything of its own.</summary>
        public bool Any => Team != null || (Requirements != null && Requirements.Count > 0) || Priority != null || Preemption != null
                           || Preemptable != null || Acquire != null || MaxWait != null || OnTimeout != null;
    }

    /// <summary>Items that walk by themselves to the next elements (its field <c>walkBy</c>).</summary>
    [Serializable]
    public sealed class WalkSettings : SettingsGroup
    {
        /// <summary>m/s (physical; 0 = they do not walk).</summary>
        [Setting("Walking speed (m/s)", Units = "m/s", Min = 0)] public double Speed;
        /// <summary>Network (default), Grid or Matrix, with the grid's / matrix's id.</summary>
        [Setting(Role = R.Choice, Choices = new[] { "Network", "Grid", "Matrix" }, Logic = L.None)] public string Route;
        /// <summary>The walk grid or travel matrix the items walk on (by its id; with the route Grid / Matrix).</summary>
        [Setting(Role = R.Structural)] public string Grid, Matrix;
        /// <summary>Set off even to a full destination and wait at its door.</summary>
        public bool WaitAtDoor;
    }

    /// <summary>A station's setup (its field <c>setup</c>).</summary>
    [Serializable]
    public sealed class SetupSettings : SettingsGroup
    {
        /// <summary>None / EachItem / LabelChange. The setup's settings are one decision of the logic view:
        /// when, the label, the first item, the time or matrix, the crew.</summary>
        [Setting(Logic = L.Resources)] public SetupWhen When = SetupWhen.None;
        /// <summary>The item label whose change asks a setup (LabelChange).</summary>
        [Setting(Role = R.Structural, Logic = L.Resources, Form = F.Label, LogicWhen = "when=LabelChange", LogicDefault = "type")] public string Label = "type";
        /// <summary>Setup for a slot's first item; default true.</summary>
        [Setting("Setup for a slot's first item", Logic = L.Resources, LogicWhen = "when!=None")] public bool SetupFirst = true;
        /// <summary>The setup's time (absent = none, unless the matrix gives it).</summary>
        [Setting("Setup time", Logic = L.Resources, LogicWhen = "when!=None")] public SamplerSettings Time;
        /// <summary>A data table <c>from</c> / <c>to</c> / <c>time</c> (its content varied as <c>data:</c>).</summary>
        [Setting(Role = R.Structural, Logic = L.Resources, LogicWhen = "when!=None")] public string Matrix;
        /// <summary>Setup crew stays for the process.</summary>
        [Setting("Setup crew stays for the process", Logic = L.Resources, LogicWhen = "when!=None")] public bool KeepForProcess;
        /// <summary>The setup runs after the item leaves its slot (a turnover), not before the next item (EachItem only).</summary>
        [Setting("Setup after the item leaves", Logic = L.Resources, LogicWhen = "when=EachItem")] public bool After;
        /// <summary>With <c>after</c>: an item with a place reserved here may come once no more than this time of the turn is left.</summary>
        [Setting("Ready ahead of the turn's end", Units = "time", Min = 0, Logic = L.Resources, LogicWhen = "after=true")] public double ReadyAhead;
        /// <summary>The setup crew.</summary>
        public SetupCrewSettings SetupBy;
    }

    /// <summary>A setup crew (<c>setup.setupBy</c>).</summary>
    [Serializable]
    public sealed class SetupCrewSettings : SettingsGroup
    {
        /// <summary>The resource team (by id or name).</summary>
        [Setting(Role = R.Structural, Logic = L.Resources)] public string Team;
        /// <summary>The kinds of members needed (records; absent = one member of the team).</summary>
        [Setting(Logic = L.Resources)] public List<RequirementSettings> Requirements;
        /// <summary>The priority of its requests: an expression (a number, or over the item and the element).</summary>
        [Setting(Role = R.Expression, Logic = L.Resources, Context = "priority", LogicDefaultValue = "1")] public string Priority;
        /// <summary>How a request of higher priority takes its members (<see cref="PreemptMode"/>).</summary>
        [Setting(Logic = L.Resources)] public PreemptMode Preemption = PreemptMode.None;
        /// <summary>Setup crew can be preempted; default true.</summary>
        [Setting("Setup crew can be preempted", Logic = L.Resources)] public bool Preemptable = true;
        /// <summary>How the members are acquired (<see cref="AcquireOrder"/>).</summary>
        [Setting(Logic = L.Resources)] public AcquireOrder Acquire = AcquireOrder.AllAtOnce;
        /// <summary>The longest wait for the resources: a number or an expression (absent = no limit).</summary>
        [Setting(Role = R.Expression, Units = "time", Logic = L.Wait, Context = "maxWait", LogicDefaultValue = "0")] public string MaxWait;
        [Setting(Role = R.Choice, Choices = new[] { nameof(TimeoutAction.KeepWaiting), nameof(TimeoutAction.GiveUp) }, Logic = L.Wait, LogicDefaultValue = "KeepWaiting", LogicWhen = "maxWait!=|0")] public string OnTimeout;
    }

    // ── element types ────────────────────────────────────────────────────

    /// <summary>The settings of a source (<see cref="Source"/>): arrivals by an inter-arrival distribution or a schedule table.</summary>
    [Serializable, SettingGroupsOf(SettingGroups.Routing | SettingGroups.Transport | SettingGroups.Walk)]
    public sealed class SourceSettings : ElementSettings
    {
        /// <summary>Schedule (its arrivals table), InterArrival (its inter-arrival distribution) or RateTable (a Poisson
        /// process whose rate changes by period: <see cref="RatePeriods"/> or a table with the columns Start and Rate).</summary>
        [Setting(Role = R.Choice, Choices = new[] { "Schedule", "InterArrival", "RateTable" }, Logic = L.None)] public string Mode = "Schedule";
        /// <summary>Inter-arrival time.</summary>
        [Setting("Inter-arrival time")] public SamplerSettings InterArrivalDistribution;
        /// <summary>RateTable: the periods (start, rate per model time unit, labels), by start; empty = the table (the data
        /// table / file / table source, columns Start, Rate, optional Name, the others labels).</summary>
        public List<RatePeriodSettings> RatePeriods;
        /// <summary>The schedule (column → cells), as loaded.</summary>
        [Setting(Role = R.Structural), System.NonSerialized] public Dictionary<string, List<string>> ArrivalsTable;
        /// <summary>The table's file / a table read at build time: a study varies them (<c>Owner.table=A.csv|B.csv</c>).</summary>
        [Setting(Role = R.File)] public string FileName, TableSource;
        /// <summary>Schedule arrivals: the Excel sheet, the database and the data table they are read from.</summary>
        [Setting(Role = R.Structural)] public string SheetName, TableDatabase, DataTable;
        /// <summary>Labels set on each new item (name = expression records).</summary>
        [Setting(Role = R.Structural, Logic = L.Labels, Form = F.Assignments, Context = "label")] public List<string> CreateLabels;
        /// <summary>Demand factor; default 1.0.</summary>
        [Setting("Demand factor", Min = 0.01)] public double DemandFactor = 1.0;
        /// <summary>InterArrival: the items that come together at each arrival (a batch); default 1.</summary>
        [Setting("Items per arrival", Min = 1)] public int ItemsPerArrival = 1;
        /// <summary>Arrivals on stop (<see cref="SourceStopPolicy"/>); default Hold.</summary>
        [Setting(Logic = L.None)] public SourceStopPolicy ArrivalsOnStop = SourceStopPolicy.Hold;
        /// <summary>The size of the items' 3D model (m).</summary>
        [Setting("Item width (m)", Units = "m", Min = 0)] public double? ModelWidth;
        /// <summary>Item height (m).</summary>
        [Setting("Item height (m)", Units = "m", Min = 0)] public double? ModelHeight;
        /// <summary>Item length (m).</summary>
        [Setting("Item length (m)", Units = "m", Min = 0)] public double? ModelLength;
        /// <summary>The height of the load floor of its items' model (m).</summary>
        [Setting(Units = "m", Min = 0)] public double? ModelLoadFloor;
        /// <summary>Schedule: the column of the table that says on which carrier (a lorry, a pallet) the items of a row come: those of
        /// consecutive rows of one time and one value come inside one item (<see cref="ScheduleSource.CarrierColumn"/>). Empty = loose.</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public string CarrierColumn;
        /// <summary>The size of the carriers' 3D model (m).</summary>
        [Setting("Carrier width (m)", Units = "m", Min = 0)] public double? CarrierModelWidth;
        /// <summary>Carrier height (m).</summary>
        [Setting("Carrier height (m)", Units = "m", Min = 0)] public double? CarrierModelHeight;
        /// <summary>Carrier length (m).</summary>
        [Setting("Carrier length (m)", Units = "m", Min = 0)] public double? CarrierModelLength;
        /// <summary>The height of the load floor of the carriers' model (m).</summary>
        [Setting(Units = "m", Min = 0)] public double? CarrierModelLoadFloor;
    }

    /// <summary>One period of a rate-table source (<c>ratePeriods[i]</c>): from <c>start</c> (model time) the
    /// arrivals come at <c>rate</c> per model time unit (0 = none) until the next period's start — the last one's rate holds
    /// to the end; its items get <c>labels</c> (<c>name = expression</c> records).</summary>
    [Serializable]
    public sealed class RatePeriodSettings : SettingsGroup
    {
        /// <summary>When the period starts (model time, ≥ 0, increasing).</summary>
        [Setting("Period start", Units = "time", Min = 0)] public double Start;
        /// <summary>Arrivals per model time unit in the period (0 = none).</summary>
        [Setting("Arrival rate", Units = "1/time", Min = 0)] public double Rate;
        /// <summary>Labels set on the period's items (name = expression records).</summary>
        [Setting(Role = R.Structural, Logic = L.Labels, Form = F.Assignments, Context = "label")] public List<string> Labels;

        /// <summary>A period of the given values.</summary>
        public static RatePeriodSettings Of(double start, double rate, params string[] labels)
            => new RatePeriodSettings { Start = start, Rate = rate, Labels = labels != null && labels.Length > 0 ? new List<string>(labels) : null };
    }

    /// <summary>The settings of a queue (<see cref="ItemsQueue"/>): its capacity, offer order, gate, setup grouping and max wait.</summary>
    [Serializable]
    public sealed class QueueSettings : ElementSettings
    {
        /// <summary>Capacity; default 100.</summary>
        [Setting("Capacity", Min = 1)] public int Capacity = 100;
        /// <summary>Offer order (<see cref="OfferOrder"/>); default FIFO.</summary>
        [Setting(Logic = L.Order, LogicDefault = "FIFO")] public OfferOrder OfferOrder = OfferOrder.FIFO;
        /// <summary>The order the held items are offered in: order keys <c>key [desc], key …</c>, each a label or an expression
        /// over the item and the queue (<see cref="ItemOrder"/>); empty = arrival order.</summary>
        [Setting(Role = R.Structural, Logic = L.Order, Form = F.OrderKeys, Context = "offerSort")] public string OfferSort;
        /// <summary>The release rule's type name (an <see cref="SimuLean.Rules.IReleaseRule"/>) instead of
        /// <see cref="OfferSort"/>: it scores each held item, offered best first, ties in arrival order. Not with OfferSort.</summary>
        [Setting(Role = R.Rule, Logic = L.Order, Form = F.Rule)] public string OfferRule;
        /// <summary>Items looked at.</summary>
        [Setting("Items looked at", Min = 0, Logic = L.Order, LogicWhen = "offerOrder=AnyAccepted")] public int OfferScan;
        /// <summary>Released on command: items leave only when a reaction releases them.</summary>
        [Setting(Logic = L.Order)] public bool Gated;
        /// <summary>Group items by the receiver's setup.</summary>
        [Setting("Group items by the receiver's setup", Logic = L.Order)] public bool GroupBySetup;
        /// <summary>Most items in a row ahead of the oldest.</summary>
        [Setting("Most items in a row ahead of the oldest (0 = no limit)", Min = 0, Logic = L.Order, LogicWhen = "groupBySetup=true")] public int GroupLimit;
        /// <summary>Reneging: an item's max wait (a number or an expression), what it does then, where it goes.</summary>
        [Setting(Role = R.Expression, Units = "time", Logic = L.Wait, Context = "maxWait", LogicDefaultValue = "0")] public string MaxWait;
        /// <summary>What a timeout does (<see cref="TimeoutAction"/>).</summary>
        [Setting(Role = R.Choice, Options = typeof(TimeoutAction), Logic = L.Wait, LogicDefaultValue = "KeepWaiting", LogicWhen = "maxWait!=|0")] public string OnTimeout;
        /// <summary>Reroute on a timeout: the element the item goes to (a Queue's GiveUp leaves by it too).</summary>
        [Setting(Role = R.Structural, Logic = L.Wait, LogicWhen = "maxWait!=|0;onTimeout=Reroute|GiveUp")] public string TimeoutTarget;
        /// <summary>The item label naming the work node that is the item's place here (empty = none).</summary>
        [Setting(Role = R.Structural, Logic = L.Placement, Form = F.Label)] public string SlotLabel;
        /// <summary>The team member it rides on (a crane's platform: carriers drop and take its items at the place of
        /// <see cref="RideNodes"/> nearest to that member); empty = it stays at its location.</summary>
        [Setting(Role = R.Structural)] public string RidesOn;
        /// <summary>The places it can be at while it rides (network nodes, e.g. one per bay along the crane's rail).</summary>
        [Setting(Role = R.Structural)] public List<string> RideNodes;
    }

    /// <summary>The settings of a length-limited queue (<see cref="LengthLimitedQueue"/>): lanes filled by the items' length.</summary>
    [Serializable]
    public sealed class LengthLimitedQueueSettings : ElementSettings
    {
        /// <summary>The length of each lane (absent = one lane of 10); each one positive.</summary>
        [Setting("Lane lengths", Units = "m", Min = 0)] public double[] LaneLengths;
        /// <summary>The room between two items.</summary>
        [Setting("Gap", Units = "m", Min = 0)] public double Gap = 0.2;
        /// <summary>The length of an item without the length label.</summary>
        [Setting("Default item length", Units = "m", Min = 0)] public double DefaultItemLength = 1.0;
        /// <summary>The conveying speed (0 = no transit time; above 0 the lanes are conveyors).</summary>
        [Setting("Conveying speed (0 = no transit time)", Units = "m/time", Min = 0)] public double Speed;
        /// <summary>The item label holding its length.</summary>
        [Setting(Role = R.Structural)] public string LengthLabel = "length";
        /// <summary>The most items held (0 = no limit).</summary>
        [Setting("Max items (0 = no limit)", Min = 0)] public int MaxItems;
        /// <summary>An item longer than a lane still enters it when the lane is empty.</summary>
        public bool AcceptOversizeOnEmptyLane = true;
        /// <summary>With a speed: an item standing in the accumulation rolls up at the speed when the one ahead leaves (off:
        /// it is at its new place at once).</summary>
        [Setting("Accumulated items move up at the speed")] public bool MoveUpAtSpeed;
        /// <summary>With a speed: the place of the item leaving at the front counts as free for an item on its way here (an
        /// upstream Transfer or reserving station sets off while it runs off; the hand-over still waits for the room).</summary>
        [Setting("Count the leaving front item's place for an item on its way")] public bool AdmitWhileLeaving;
        /// <summary>A slot lane (no speed): items stand in fixed slots of the default item length + the gap and stay where
        /// they are set until they leave; nothing moves up.</summary>
        [Setting("Slot lane (items stay where set)")] public bool SlotLane;
        /// <summary>With <see cref="SlotLane"/>: how a carrier reaches the slots — from the tail through the empty part, or
        /// sideways from a walkway (<see cref="SlotLaneAccess"/>).</summary>
        [Setting(Logic = L.Placement, LogicDefaultValue = "Tail", LogicWhen = "slotLane=true")] public SlotLaneAccess SlotAccess = SlotLaneAccess.Tail;
        /// <summary>With <see cref="SlotLane"/>: the location of each slot, lane by lane, head first, one per slot (a spatial
        /// carrier drops and collects each item at its slot). Absent = the element's own location.</summary>
        [Setting(Role = R.Structural)] public List<string> SlotNodes;
        /// <summary>The distance between two carriers passing the entry (0 = none): with a speed, an item enters only when a
        /// free carrier is at the entry, one per carrier (a sorter's trays, a chain conveyor's carriers).</summary>
        [Setting("Carrier pitch at the entry (0 = no carriers)", Units = "m", Min = 0)] public double EntryPitch;
        /// <summary>A time when a carrier is at the entry: carriers pass at phase + k × pitch ÷ speed.</summary>
        [Setting("Time a carrier is at the entry (phase)", Units = "time")] public double EntryPhase;
        /// <summary>The team member it rides on (a crane's platform: carriers drop and take its items at the place of
        /// <see cref="RideNodes"/> nearest to that member); empty = it stays at its location.</summary>
        [Setting(Role = R.Structural)] public string RidesOn;
        /// <summary>The places it can be at while it rides (network nodes, e.g. one per bay along the crane's rail).</summary>
        [Setting(Role = R.Structural)] public List<string> RideNodes;
        /// <summary>Photo-eyes on its lanes (<c>sensors[i]</c>): points that signal when an item's front reaches them, when its
        /// back has passed and when one stays blocked (absent = none: the lane computes and schedules nothing for them).</summary>
        public List<LaneSensorSettings> Sensors;
    }

    /// <summary>A photo-eye on a lane (<c>sensors[i]</c>): its name, where it is and its jam time.</summary>
    [Serializable]
    public sealed class LaneSensorSettings : SettingsGroup
    {
        /// <summary>Its name, unique on the lane (a reaction's <c>sensor</c>, <c>eye('Lane', 'name')</c>).</summary>
        [Setting(Role = R.Structural)] public string Name;
        /// <summary>Distance from the lane's entry.</summary>
        [Setting("Sensor distance from the entry", Units = "m", Min = 0)] public double Distance;
        /// <summary>The parallel lane it watches (0 = the first).</summary>
        [Setting(Role = R.Structural)] public int Lane;
        /// <summary>Blocked this long without a break signals a jam (0 = no jam signal).</summary>
        [Setting("Sensor jam time (0 = none)", Units = "time", Min = 0)] public double JamTime;

        /// <summary>A record of the given values.</summary>
        public static LaneSensorSettings Of(string name, double distance, int lane = 0, double jamTime = 0)
            => new LaneSensorSettings { Name = name, Distance = distance, Lane = lane, JamTime = jamTime };
    }

    /// <summary>The settings of a stacker (<see cref="Stacker"/>): it builds stacks (pallets, wagons…) at its positions and
    /// releases each one as a single item.</summary>
    [Serializable, SettingGroupsOf(SettingGroups.Flow | SettingGroups.Process | SettingGroups.Setup)]
    public sealed class StackerSettings : ElementSettings
    {
        /// <summary>The stacking positions.</summary>
        [Setting("Positions", Min = 1)] public int PositionCount = 2;
        /// <summary>The items per stack.</summary>
        [Setting("Items per stack", Min = 1)] public int Capacity = 10;
        /// <summary>The items per stack of each position (0 or absent = <see cref="Capacity"/>).</summary>
        [Setting("Items per stack, per position", Min = 1)] public int[] PositionCapacities;
        /// <summary>The highest stack (0 = no limit) and the height of an item without the height label.</summary>
        [Setting("Max stack height (0 = none)", Units = "m", Min = 0)] public double MaxHeight;
        /// <summary>The height of an item without a height label (m).</summary>
        [Setting(Units = "m", Min = 0)] public double DefaultItemHeight;
        /// <summary>How the position of an arriving item is chosen.</summary>
        [Setting(Logic = L.Placement, LogicDefault = "FirstNotFull")] public StackSelectionRule SelectionRule = StackSelectionRule.FirstNotFull;
        /// <summary>The item labels of its height, its position (written) and its key (ByKey); the stack's item type.</summary>
        [Setting(Role = R.Structural)] public string HeightLabel = "height", PositionLabel = Stacker.LabelPosition, KeyLabel = "", StackType = "Stack";
        /// <summary>An item higher than the limit still enters an empty position.</summary>
        public bool AcceptOversizeOnEmpty = true;
        /// <summary>A part stack leaves when the stacker is blocked.</summary>
        [Setting(Logic = L.Order)] public bool ReleasePartialWhenBlocked = true;
        /// <summary>The stack takes the labels of its first item.</summary>
        public bool CopyLabelsFromFirst = true;
        /// <summary>The time to place an item (absent = instantaneous).</summary>
        [Setting("Cycle time")] public SamplerSettings CycleTime;
        /// <summary>Crane mode: the network node where items are picked and one per position (absent = cycle by time).</summary>
        [Setting(Role = R.Structural)] public string PickNode;
        /// <summary>The network node of each position (for the carriers).</summary>
        [Setting(Role = R.Structural)] public List<string> PositionNodes;
    }

    /// <summary>The settings of a multi-server (<see cref="MultiServer"/>): its servers, service time and offer order.</summary>
    [Serializable, SettingGroupsOf(SettingGroups.Flow | SettingGroups.Process | SettingGroups.Setup | SettingGroups.ReserveExit)]
    public sealed class MultiServerSettings : ElementSettings
    {
        /// <summary>Servers; default 1.</summary>
        [Setting("Servers", Min = 1)] public int Capacity = 1;
        /// <summary>Service time.</summary>
        [Setting("Service time")] public SamplerSettings DelayStrategy;
        /// <summary>Offer order (<see cref="OfferOrder"/>); default FIFO.</summary>
        [Setting(Logic = L.Order)] public OfferOrder OfferOrder = OfferOrder.FIFO;
        /// <summary>Items looked at.</summary>
        [Setting("Items looked at", Min = 0, Logic = L.Order, LogicWhen = "offerOrder=AnyAccepted")] public int OfferScan;
        /// <summary>The item label naming the work node that is the item's place here (empty = none).</summary>
        [Setting(Role = R.Structural, Logic = L.Placement, Form = F.Label)] public string SlotLabel;

        /// <summary>A job that gives up may send its item to the timeout target: Reroute is the Multi-Server's only.</summary>
        protected internal override void Refine(ISettingsSchema schema)
            => schema.Choice<TimeoutAction>("processBy.onTimeout");
    }

    /// <summary>The settings of a delay: every item waits its service time, all at once; an optional capacity bounds it; with
    /// <c>reserveExit</c> an item's delay starts only once a place at its next destination is reserved.</summary>
    [Serializable, SettingGroupsOf(SettingGroups.Flow | SettingGroups.ReserveExit)]
    public sealed class DelaySettings : ElementSettings
    {
        /// <summary>Service time.</summary>
        [Setting("Service time")] public SamplerSettings DelayStrategy;
        /// <summary>Items held at once (in their delay or waiting to leave); 0 = no limit (default).</summary>
        [Setting("Capacity (items at once, 0 = no limit)", Min = 0)] public int Capacity;
        /// <summary>The item label naming the work node that is the item's place here (empty = none).</summary>
        [Setting(Role = R.Structural, Logic = L.Placement, Form = F.Label)] public string SlotLabel;
    }

    /// <summary>The settings of a conveyor junction module (<see cref="Transfer"/>): its speed, lift and the legs and headings
    /// of its inputs (in the order of the connections into it) and outputs (connection order). In a scene the legs and
    /// headings come from the module's generated body; headless they default to a 0.80 m module crossed straight.</summary>
    [Serializable, SettingGroupsOf(SettingGroups.Routing | SettingGroups.Admission)]
    public sealed class TransferSettings : ElementSettings
    {
        /// <summary>Speed along the legs.</summary>
        [Setting("Speed along the legs", Units = "m/time", Min = 0.000001)] public double Speed = 1.0;
        /// <summary>The lift's time, drawn when the heading changes by <see cref="LiftAngle"/> or more (absent = 0.82).</summary>
        [Setting("Lift time")] public SamplerSettings LiftTime;
        /// <summary>The heading change from which an item lifts.</summary>
        [Setting("Lift from a heading change of", Units = "degrees", Min = 0, Max = 180)] public double LiftAngle = Transfer.DefaultLiftAngle;
        /// <summary>Each input's leg from its edge to the centre, input order (absent = 0.4 each).</summary>
        [Setting("Input legs", Units = "m", Min = 0)] public double[] InputLegs;
        /// <summary>Each output's leg from the centre to its edge, connection order (absent = 0.4 each).</summary>
        [Setting("Output legs", Units = "m", Min = 0)] public double[] OutputLegs;
        /// <summary>Each input's heading of travel in the module's frame (absent = 0: no lift).</summary>
        [Setting("Input headings", Units = "degrees")] public double[] InputHeadings;
        /// <summary>Each output's heading of travel in the module's frame (absent = 0).</summary>
        [Setting("Output headings", Units = "degrees")] public double[] OutputHeadings;
        /// <summary>The feeders' ids in input order (the order of <see cref="InputLegs"/> and <see cref="InputHeadings"/>; a
        /// scene writes its input ports' order). Absent = the order of the connections into it.</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public List<string> Inputs;
    }

    /// <summary>The settings of an agenda (healthcare): appointments booked into the sessions of its templates.</summary>
    [Serializable]
    public sealed class AgendaSettings : ElementSettings
    {
        /// <summary>The sessions table, the no-show and cancellation probabilities (expressions) and the table of templates.</summary>
        [Setting(Role = R.Structural)] public string Sessions, NoShow, Cancel, TemplateTable;
        /// <summary>Priority label; default "priority".</summary>
        [Setting(Role = R.Structural, Logic = L.Placement, Form = F.Label)] public string PriorityLabel = "priority";
        /// <summary>Overflow (<see cref="SimuLean.Healthcare.AgendaOverflow"/>).</summary>
        [Setting(Logic = L.Placement)] public SimuLean.Healthcare.AgendaOverflow Overflow = SimuLean.Healthcare.AgendaOverflow.Ordinary;
        /// <summary>Slot (minutes); default 20.0.</summary>
        [Setting("Slot (minutes)", Units = "minutes", Min = 0.01)] public double SlotMinutes = 20.0;
        /// <summary>Lead time (days).</summary>
        [Setting("Lead time (days)", Units = "days", Min = 0)] public double LeadDays;
        /// <summary>Reserved slots per session.</summary>
        [Setting("Reserved slots per session", Min = 0)] public int ReservedPerSession;
        /// <summary>Extra slots per session; default 1.</summary>
        [Setting("Extra slots per session", Min = 0)] public int OverbookPerSession = 1;
        /// <summary>Patients arrive at their appointment time (else the source's times are kept).</summary>
        public bool ArriveOnTime;
        /// <summary>The weekly templates of the sessions and the dates without sessions.</summary>
        [Setting(Role = R.Structural)] public List<string> Templates, Holidays;
    }

    /// <summary>The settings of a combiner (<see cref="Combiner"/>): a main item and its components, assembled.</summary>
    [Serializable, SettingGroupsOf(SettingGroups.Flow | SettingGroups.Process | SettingGroups.Setup | SettingGroups.ReserveExit)]
    public sealed class CombinerSettings : ElementSettings
    {
        /// <summary>Components required; default { 2 }.</summary>
        [Setting("Components required", Min = 1, Logic = L.None)] public int[] Requirements = { 2 };
        /// <summary>Components travel with the item.</summary>
        [Setting("Components travel with the item")] public bool BatchMode;
        /// <summary>Requirements from the main item's labels.</summary>
        [Setting("Requirements from the main item's labels", Logic = L.None)] public bool UpdateRequirements;
        /// <summary>Assemblies in parallel; default 1.</summary>
        [Setting("Assemblies in parallel", Min = 1)] public int Capacity = 1;
        /// <summary>Components per layer of the load (0 = by footprint).</summary>
        [Setting("Components per layer of the load (0 = by footprint)", Min = 0)] public int PartsPerLayer;
        /// <summary>The labels of the main item that set the requirements (with requirements from the labels).</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public List<string> UpdateLabels;
        /// <summary>Height label.</summary>
        [Setting(Role = R.Structural)] public string HeightLabel = SimuLean.Storage.StorageSystem.DefaultHeightLabel;
        /// <summary>Decanting: each component's units are added to the main item's stock label <c>&lt;stockLabelPrefix&gt;&lt;SKU&gt;</c>
        /// when the process ends (<see cref="Combiner.StockFromComponents"/>).</summary>
        [Setting("Components become stock labels of the main item", Logic = L.None)] public bool StockFromComponents;
        /// <summary>Each component label the main item lacks is copied onto it (the first component wins).</summary>
        [Setting("Copy the components' labels to the main item", Logic = L.None)] public bool CopyComponentLabels;
        /// <summary>The component's label naming its SKU (absent = its type); default "sku".</summary>
        [Setting(Role = R.Structural)] public string StockSkuLabel = PickFace.SkuLabel;
        /// <summary>The component's numeric label holding its units (absent = 1); default "units".</summary>
        [Setting(Role = R.Structural)] public string StockUnitsLabel = Combiner.DefaultStockUnitsLabel;
        /// <summary>The prefix of the main item's stock labels; default "stock_".</summary>
        [Setting(Role = R.Structural)] public string StockLabelPrefix = PickingStation.DefaultStockLabelPrefix;
        /// <summary>What a component input accepts: Default / SingleLabel / MultiLabel.</summary>
        [Setting(Role = R.Choice, Choices = new[] { "Default", "SingleLabel", "MultiLabel", "Custom" }, Logic = L.Admission)] public string PullModeType = "Default";
        /// <summary>The single label name and single label value.</summary>
        [Setting(Role = R.Structural, Logic = L.Admission, LogicWhen = "pullModeType=SingleLabel")] public string SingleLabelName = "type", SingleLabelValue = "";
        /// <summary>MultiLabel admission of the components: the label / value records (<c>multiLabelPairs[i]</c>).</summary>
        [Setting(Role = R.Structural, Logic = L.Admission, LogicWhen = "pullModeType=MultiLabel")] public List<LabelValueSettings> MultiLabelPairs;
        /// <summary>The element ids feeding its inputs, in input order.</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public List<string> InputOrder;
        /// <summary>Service time.</summary>
        [Setting("Service time")] public SamplerSettings DelayStrategy;
        /// <summary>The item label naming the work node that is the main item's place here (empty = none).</summary>
        [Setting(Role = R.Structural, Logic = L.Placement, Form = F.Label)] public string SlotLabel;
    }

    /// <summary>The settings of a sink: the items that end here.</summary>
    [Serializable, SettingGroupsOf(SettingGroups.Admission | SettingGroups.Pull)]
    public sealed class SinkSettings : ElementSettings
    {
        /// <summary>Keep the items that end here (for reading them after the run) instead of dropping them.</summary>
        public bool KeepItems;
    }

    /// <summary>The settings of a separator (<see cref="Separator"/>): it unpacks a container's sub-items or splits an item into
    /// copies.</summary>
    [Serializable]
    public sealed class SeparatorSettings : ElementSettings
    {
        /// <summary>Unpack (the sub-items leave, the container through port <c>empties</c>) or Split (copies).</summary>
        [Setting(Logic = L.None)] public SeparatorMode Mode = SeparatorMode.Unpack;
        /// <summary>The order the sub-items leave in (Fifo = as they were put in).</summary>
        [Setting(Logic = L.Order, LogicDefault = "Fifo")] public UnpackOrder UnpackOrder = UnpackOrder.Fifo;
        /// <summary>The items it holds at once.</summary>
        [Setting("Items held", Min = 1)] public int Capacity = 1;
        /// <summary>The process time and (Split) the number of items out, itself included (absent = no process time / 1).</summary>
        [Setting("Process time")] public SamplerSettings ProcessTime;
        /// <summary>Split quantity.</summary>
        [Setting("Split quantity")] public SamplerSettings SplitQuantity;
        /// <summary>The location of each of its places (a transfer lane's truck places side by side): an item keeps the place
        /// it arrived at, and a spatial carrier collects its pieces there. Absent = the separator's own location.</summary>
        [Setting(Role = R.Structural)] public List<string> SlotNodes;
    }

    /// <summary>The settings of a line-side unpacker (<see cref="LineSideUnpacker"/>): it holds carriers at the line and hands
    /// their pieces one at a time.</summary>
    [Serializable]
    public sealed class LineSideUnpackerSettings : ElementSettings
    {
        /// <summary>The carriers it holds at once.</summary>
        [Setting("Carriers held", Min = 1)] public int Capacity = 2;
        /// <summary>The order its pieces leave a carrier in.</summary>
        [Setting(Logic = L.Order, LogicDefault = "Fifo")] public UnpackOrder UnpackOrder = UnpackOrder.Fifo;
        /// <summary>The time per piece and to change carrier (absent = no time).</summary>
        [Setting("Time per piece")] public SamplerSettings PieceTime;
        /// <summary>Carrier change time.</summary>
        [Setting("Carrier change time")] public SamplerSettings ChangeTime;
        /// <summary>The change time comes before the first carrier too (default false: the first is already in place).</summary>
        [Setting("Change time before the first carrier too", Logic = L.None)] public bool ChangeTimeFirst;
        /// <summary>The pieces take the carrier's labels.</summary>
        [Setting(Logic = L.None)] public bool CopyCarrierLabels;
        /// <summary>An emptied carrier keeps its place until it leaves.</summary>
        public bool EmptiesUseCapacity = true;
    }

    /// <summary>The settings of a pick face (<see cref="SimuLean.Storage.PickFace"/>): it holds unit loads of one
    /// SKU, hands out their pieces and reorders loads by a kanban rule; its emptied loads leave through port
    /// <c>empties</c>.</summary>
    [Serializable]
    public sealed class PickFaceSettings : ElementSettings
    {
        /// <summary>Its SKU (required) and the item types of its loads and pieces (empty = the SKU).</summary>
        [Setting(Role = R.Structural)] public string Sku, LoadType, PieceType;
        /// <summary>The unit loads it holds (open + reserve).</summary>
        [Setting("Unit loads held (open + reserve)", Min = 1)] public int Positions = 1;
        /// <summary>It orders when the loads held + on order fall to this.</summary>
        [Setting("Reorder point (loads held + on order)", Min = 0, Logic = L.Replenishment)] public int ReorderPoint;
        /// <summary>The loads ordered each time.</summary>
        [Setting("Loads per replenishment", Min = 1, Logic = L.Replenishment)] public int ReorderQuantity = 1;
        /// <summary>The pieces of each of its own loads (the initial fill).</summary>
        [Setting("Pieces per load (initial fill)", Min = 0)] public int PiecesPerLoad = 1;
        /// <summary>It starts with its positions full.</summary>
        public bool StartFull;
        /// <summary>The size of the loads' 3D model (m; absent = no model): given to loads without size labels.</summary>
        [Setting("Load width (m)", Units = "m", Min = 0)] public double? ModelWidth;
        /// <summary>Load height (m).</summary>
        [Setting("Load height (m)", Units = "m", Min = 0)] public double? ModelHeight;
        /// <summary>Load length (m).</summary>
        [Setting("Load length (m)", Units = "m", Min = 0)] public double? ModelLength;
        /// <summary>The height of the load floor of its items' model (m).</summary>
        [Setting(Units = "m", Min = 0)] public double? ModelLoadFloor;
        /// <summary>The size of the pieces' 3D model (m; absent = no model).</summary>
        [Setting("Piece width (m)", Units = "m", Min = 0)] public double? PieceModelWidth;
        /// <summary>Piece height (m).</summary>
        [Setting("Piece height (m)", Units = "m", Min = 0)] public double? PieceModelHeight;
        /// <summary>Piece length (m).</summary>
        [Setting("Piece length (m)", Units = "m", Min = 0)] public double? PieceModelLength;
        /// <summary>The height of the load floor of the pieces' model (m).</summary>
        [Setting(Units = "m", Min = 0)] public double? PieceModelLoadFloor;
    }

    /// <summary>The settings of a base-stock replenisher (<see cref="SimuLean.Storage.BaseStockReplenisher"/>): it
    /// orders truckloads of unit loads to keep each SKU's base stock.</summary>
    [Serializable]
    public sealed class ReplenisherSettings : ElementSettings
    {
        /// <summary>The SKUs it replenishes (<c>skus[i]</c>).</summary>
        public List<ReplenisherSkuSettings> Skus = new List<ReplenisherSkuSettings>();
        /// <summary>The storages whose retrievals (a load each) and the picking stations whose picks (a stock unit per piece)
        /// count as consumption (element names; empty = the storages it delivers to).</summary>
        [Setting(Role = R.Structural)] public List<string> Observe;
        /// <summary>The unit loads per truck.</summary>
        [Setting("Unit loads per truck", Min = 1)] public int TruckloadSize = 1;
        /// <summary>The time from an order to its truck (absent = 0).</summary>
        [Setting("Lead time")] public SamplerSettings LeadTime;
        /// <summary>When trucks can be unloaded (a weekly shift pattern; absent = always), where the initial stock goes (an
        /// element name; absent = its first destination), and the item types of its loads and pieces (empty = the SKU).</summary>
        [Setting(Role = R.Structural)] public string UnloadingWindows, InitialStockTarget, LoadType, PieceType;
        /// <summary>The size of the loads' 3D model (m; absent = no model).</summary>
        [Setting("Load width (m)", Units = "m", Min = 0)] public double? ModelWidth;
        /// <summary>Load height (m).</summary>
        [Setting("Load height (m)", Units = "m", Min = 0)] public double? ModelHeight;
        /// <summary>Load length (m).</summary>
        [Setting("Load length (m)", Units = "m", Min = 0)] public double? ModelLength;
        /// <summary>The height of the load floor of its items' model (m).</summary>
        [Setting(Units = "m", Min = 0)] public double? ModelLoadFloor;
        /// <summary>The size of the pieces' 3D model (m; absent = no model): given to pieces without size labels.</summary>
        [Setting("Piece width (m)", Units = "m", Min = 0)] public double? PieceModelWidth;
        /// <summary>Piece height (m).</summary>
        [Setting("Piece height (m)", Units = "m", Min = 0)] public double? PieceModelHeight;
        /// <summary>Piece length (m).</summary>
        [Setting("Piece length (m)", Units = "m", Min = 0)] public double? PieceModelLength;
        /// <summary>The height of the load floor of the pieces' model (m).</summary>
        [Setting(Units = "m", Min = 0)] public double? PieceModelLoadFloor;
    }

    /// <summary>A SKU of a replenisher (<c>skus[i]</c>).</summary>
    [Serializable]
    public sealed class ReplenisherSkuSettings : SettingsGroup
    {
        /// <summary>The SKU.</summary>
        [Setting(Role = R.Structural)] public string Sku;
        /// <summary>The pieces of each of its unit loads.</summary>
        [Setting("Pieces per load", Min = 0)] public int PiecesPerLoad = 1;
        /// <summary>The loads in stock at the start.</summary>
        [Setting("Initial loads", Min = 0)] public int InitialLoads;
        /// <summary>Stock units per piece, written on each piece as its label <c>units</c> (0 = no label: a piece is one
        /// unit).</summary>
        [Setting("Stock units per piece", Min = 0)] public int UnitsPerPiece;
        /// <summary>Loads are requested when the inventory position (stock units on hand + on order) falls to this; -1 =
        /// base stock (each load's worth consumed is requested again).</summary>
        [Setting("Reorder point (stock units on hand + on order; -1 = base stock)", Min = -1, Logic = L.Replenishment)] public int ReorderPoint = -1;
        /// <summary>Loads on order at the start (the pipeline: ordered at time 0).</summary>
        [Setting("Loads on order at the start", Min = 0, Logic = L.None)] public int InitialOnOrder;
    }

    /// <summary>The settings of a milk run (<see cref="SimuLean.Resources.MilkRun"/>): a train of its Transport team
    /// (<c>transportBy</c>) carrying items along flows from origins to stops, on fixed tours (tour types, a pattern, a
    /// departure rule). Element references are config ids or element names.</summary>
    [Serializable, SettingGroupsOf(SettingGroups.Transport)]
    public sealed class MilkRunSettings : ElementSettings
    {
        /// <summary>The depot's name and network node.</summary>
        [Setting(Role = R.Structural)] public string DepotName = "Depot", DepotNode;
        /// <summary>The tour types in order (<c>A, B, B</c>; empty = every type once) and how it is followed.</summary>
        [Setting(Role = R.Structural, Logic = L.Dispatch)] public List<string> Pattern;
        /// <summary>The item label naming a carrier's type; where empties go.</summary>
        [Setting(Role = R.Structural)] public string TypeLabel, EmptiesDestination;
        /// <summary>Pattern mode (<see cref="SimuLean.Resources.MilkRunPatternMode"/>).</summary>
        [Setting(Logic = L.Dispatch)] public SimuLean.Resources.MilkRunPatternMode PatternMode = SimuLean.Resources.MilkRunPatternMode.Cyclic;
        /// <summary>When a tour leaves (Ready / Schedule / Timetable) and what makes it ready.</summary>
        [Setting(Logic = L.Dispatch)] public SimuLean.Resources.MilkRunDeparture Departure = SimuLean.Resources.MilkRunDeparture.Ready;
        /// <summary>Ready rule (<see cref="SimuLean.Resources.MilkRunReadyRule"/>); default Any.</summary>
        [Setting(Logic = L.Dispatch, LogicWhen = "departure!=Schedule")] public SimuLean.Resources.MilkRunReadyRule ReadyRule = SimuLean.Resources.MilkRunReadyRule.Any;
        /// <summary>Origin access (<see cref="SimuLean.Resources.MilkRunOriginAccess"/>).</summary>
        [Setting(Logic = L.Dispatch)] public SimuLean.Resources.MilkRunOriginAccess OriginAccess = SimuLean.Resources.MilkRunOriginAccess.Head;
        /// <summary>Departure times of a timetable (in its cycle).</summary>
        [Setting(Units = "time", Min = 0)] public double[] Timetable;
        /// <summary>The time to load / unload an empty carrier (absent = the team's).</summary>
        [Setting("Empties load time")] public SamplerSettings EmptiesLoadTime;
        /// <summary>Empties unload time.</summary>
        [Setting("Empties unload time")] public SamplerSettings EmptiesUnloadTime;
        /// <summary>The longest wait for a ready tour (ReadyRule All).</summary>
        [Setting("Max wait for a ready tour", Units = "time", Min = 0, Logic = L.Dispatch)] public double ReadyMaxWait;
        /// <summary>Departure interval (time).</summary>
        [Setting("Departure interval", Units = "time", Min = 0)] public double DepartureInterval;
        /// <summary>First departure (time).</summary>
        [Setting("First departure", Units = "time", Min = 0)] public double FirstDeparture;
        /// <summary>Timetable cycle (time).</summary>
        [Setting("Timetable cycle", Units = "time", Min = 0)] public double TimetableCycle;
        /// <summary>The carriers a train takes (0 = no limit).</summary>
        [Setting("Train capacity (carriers, 0 = no limit)", Min = 0)] public int Capacity;
        /// <summary>Trains; default 1.</summary>
        [Setting("Trains", Min = 1)] public int Trains = 1;
        /// <summary>A leg's time also holds the other way.</summary>
        [Setting("Legs both ways")] public bool SymmetricLegs;
        /// <summary>Its stops (<c>stops[i]</c>), flows, the departure rule of some flows, tour types, capacities per carrier
        /// type and leg times.</summary>
        public List<MilkRunStopSettings> Stops;
        /// <summary>Its flows (<c>flows[i]</c>): what goes from where to which stop.</summary>
        public List<MilkRunFlowSettings> Flows;
        /// <summary>When a flow is ready for a tour.</summary>
        public List<MilkRunReadinessSettings> FlowReadiness;
        /// <summary>The kinds of tour (flows and stops).</summary>
        public List<MilkRunTourTypeSettings> TourTypes;
        /// <summary>Carriers per train by item type.</summary>
        public List<MilkRunTypeCapacitySettings> CapacityByType;
        /// <summary>The time of each leg between two stops.</summary>
        public List<MilkRunLegSettings> Legs;
    }

    /// <summary>A stop of a milk run (<c>stops[i]</c>).</summary>
    [Serializable]
    public sealed class MilkRunStopSettings : SettingsGroup
    {
        /// <summary>Its name, its network node (absent = where its destinations stand), where its empties come from and go
        /// (absent = the milk run's) and which empties it collects (an expression over the item and the origin; absent = all).</summary>
        [Setting(Role = R.Structural)] public string Name, Location;
        /// <summary>The elements whose empties the train takes back from this stop.</summary>
        [Setting(Role = R.Structural)] public List<string> EmptiesOrigins;
        /// <summary>The empties destination and empties filter.</summary>
        [Setting(Role = R.Structural, Logic = L.Routing)] public string EmptiesDestination, EmptiesFilter;

        /// <summary>A record of the given values.</summary>
        public static MilkRunStopSettings Of(string name, string location, IEnumerable<string> emptiesOrigins, string emptiesDestination = "", string emptiesFilter = "")
            => new MilkRunStopSettings
            {
                Name = name, Location = Blank(location), EmptiesOrigins = emptiesOrigins != null ? new List<string>(emptiesOrigins) : null,
                EmptiesDestination = Blank(emptiesDestination), EmptiesFilter = Blank(emptiesFilter),
            };

        internal static string Blank(string s) => string.IsNullOrWhiteSpace(s) ? null : s;
    }

    /// <summary>A flow of a milk run (<c>flows[i]</c>; it was a record <c>name|origin|stop|destination|max|load|unload|filter</c>).</summary>
    [Serializable]
    public sealed class MilkRunFlowSettings : SettingsGroup
    {
        /// <summary>Its name, origin, stop and destination.</summary>
        [Setting(Role = R.Structural)] public string Name, Origin, Stop, Destination;
        /// <summary>The most carriers per tour (0 = no limit).</summary>
        [Setting("Carriers per tour (0 = no limit)", Min = 0)] public int MaxPerTour;
        /// <summary>The time to load / unload one of its carriers (absent = the team's).</summary>
        [Setting("Flow load time")] public SamplerSettings LoadTime;
        /// <summary>Flow unload time.</summary>
        [Setting("Flow unload time")] public SamplerSettings UnloadTime;
        /// <summary>The items it carries (an expression over the item and the origin; absent = all).</summary>
        [Setting(Role = R.Structural, Logic = L.Routing, Form = F.Expression, Context = "milkRunFilter")] public string Filter;

        /// <summary>A record of the given values.</summary>
        public static MilkRunFlowSettings Of(string name, string origin, string stop, string destination, int maxPerTour = 0,
                                             SamplerSettings loadTime = null, SamplerSettings unloadTime = null, string filter = "")
            => new MilkRunFlowSettings
            {
                Name = name, Origin = origin, Stop = stop, Destination = destination, MaxPerTour = maxPerTour,
                LoadTime = loadTime, UnloadTime = unloadTime, Filter = MilkRunStopSettings.Blank(filter),
            };
    }

    /// <summary>The departure rule of a flow (<c>flowReadiness[i]</c>): a full load of <c>minPerTour</c>
    /// carriers; an optional flow neither makes a tour ready nor holds it back.</summary>
    [Serializable]
    public sealed class MilkRunReadinessSettings : SettingsGroup
    {
        /// <summary>The flow it is about (by name).</summary>
        [Setting(Role = R.Structural)] public string Flow;
        /// <summary>Carriers for a ready flow.</summary>
        [Setting("Carriers for a ready flow", Min = 0)] public int MinPerTour;
        /// <summary>Not needed for the tour to be ready.</summary>
        public bool Optional;

        /// <summary>A record of the given values.</summary>
        public static MilkRunReadinessSettings Of(string flow, int minPerTour, bool optional)
            => new MilkRunReadinessSettings { Flow = flow, MinPerTour = minPerTour, Optional = optional };
    }

    /// <summary>A tour type (<c>tourTypes[i]</c>): its flows (empty = all) and stops (empty = the stops of its flows).</summary>
    [Serializable]
    public sealed class MilkRunTourTypeSettings : SettingsGroup
    {
        /// <summary>Its name (unique in its list).</summary>
        [Setting(Role = R.Structural)] public string Name;
        /// <summary>The flows the tour serves and its stops (by name).</summary>
        [Setting(Role = R.Structural)] public List<string> Flows, Stops;

        /// <summary>A record of the given values.</summary>
        public static MilkRunTourTypeSettings Of(string name, IEnumerable<string> flows, IEnumerable<string> stops = null)
            => new MilkRunTourTypeSettings
            {
                Name = name, Flows = flows != null ? new List<string>(flows) : null, Stops = stops != null ? new List<string>(stops) : null,
            };
    }

    /// <summary>The carriers of one type a train takes (<c>capacityByType[i]</c>).</summary>
    [Serializable]
    public sealed class MilkRunTypeCapacitySettings : SettingsGroup
    {
        /// <summary>The item type.</summary>
        [Setting(Role = R.Structural)] public string Type;
        /// <summary>Carriers of the type per train.</summary>
        [Setting("Carriers of the type per train", Min = 0)] public int Capacity;
    }

    /// <summary>A leg's time (<c>legs[i]</c>): from, to and its time (required).</summary>
    [Serializable]
    public sealed class MilkRunLegSettings : SettingsGroup
    {
        /// <summary>The stops it joins.</summary>
        [Setting(Role = R.Structural)] public string From, To;
        /// <summary>Leg time.</summary>
        [Setting("Leg time")] public SamplerSettings Time;

        /// <summary>A record of the given values.</summary>
        public static MilkRunLegSettings Of(string from, string to, SamplerSettings time) => new MilkRunLegSettings { From = from, To = to, Time = time };
    }

    /// <summary>A named order (<c>namedOrders[i]</c>) of a resource team: its <c>requestOrder</c> or
    /// <c>resourceOrder</c> may name it, which makes the order a choice for the optimiser / Experimenter.</summary>
    [Serializable]
    public sealed class NamedOrderSettings : SettingsGroup
    {
        /// <summary>The order's name and its query (a list query / order over the requests: <c>|priority desc</c>).</summary>
        [Setting(Role = R.Structural, Logic = L.Dispatch)] public string Name, Query;

        /// <summary>A record of the given values.</summary>
        public static NamedOrderSettings Of(string name, string query) => new NamedOrderSettings { Name = name, Query = query ?? "" };
    }

    /// <summary>The settings of a call-off point (<see cref="CallOffPoint"/>): each passing vehicle gets its sequence number
    /// and the orders of every family are sent through the family's port.</summary>
    [Serializable]
    public sealed class CallOffPointSettings : ElementSettings
    {
        /// <summary>What is called off for each vehicle, one record per family (<c>families[i]</c>).</summary>
        public List<CallOffFamilySettings> Families;
        /// <summary>The label with the sequence number given to vehicles without one (empty = none).</summary>
        [Setting(Role = R.Structural)] public string SequenceLabel = "vehicle";
        /// <summary>Renumber vehicles that already carry the sequence label.</summary>
        public bool OverwriteSequence;
    }

    /// <summary>A call-off family (<c>families[i]</c> of a call-off point, <c>stations[i].family</c> of a paced line): what is
    /// ordered or fitted per vehicle.</summary>
    [Serializable]
    public sealed class CallOffFamilySettings : SettingsGroup
    {
        /// <summary>Its name, also its port (empty = the default: <c>Family&lt;n&gt;</c>, a line station's name).</summary>
        [Setting(Role = R.Structural)] public string Name;
        /// <summary>The type of its orders.</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public string OrderType = "CallOff";
        /// <summary>Pieces per vehicle (positions 1..quantity, one order each).</summary>
        [Setting("Pieces per vehicle", Min = 1)] public int Quantity = 1;
        /// <summary>Only vehicles meeting this expression need the family (empty = all).</summary>
        [Setting(Role = R.Structural, Logic = L.Admission, Form = F.Expression, Context = "callOff")] public string Condition;
        /// <summary>The label of the drawn reference on each order.</summary>
        [Setting(Role = R.Structural)] public string ReferenceLabel = "reference";
        /// <summary>Reference choice tables, one per position or one for all (none = no reference): <c>referenceTables[i]</c>.</summary>
        public List<ReferenceTableSettings> ReferenceTables;
    }

    /// <summary>A reference choice table of a call-off family (<c>referenceTables[i]</c>):
    /// the references and their weights (<c>choices[j]</c>).</summary>
    [Serializable]
    public sealed class ReferenceTableSettings : SettingsGroup
    {
        /// <summary>The references and their weights.</summary>
        public List<ReferenceChoiceSettings> Choices = new List<ReferenceChoiceSettings>();

        /// <summary>A table written as text <c>R1:0.3|R2:0.7</c> (a weight left out = 1; the inspector's form).</summary>
        public static ReferenceTableSettings Parse(string table)
        {
            var t = new ReferenceTableSettings();
            foreach (var (value, weight) in SimuLean.Stochastics.Distributions.DiscreteChoice.ParseEntries(table))
                t.Choices.Add(new ReferenceChoiceSettings { Reference = value, Weight = weight });
            return t;
        }
    }

    /// <summary>A reference of a choice table (<c>choices[j]</c>) and its weight (relative; ≥ 0).</summary>
    [Serializable]
    public sealed class ReferenceChoiceSettings : SettingsGroup
    {
        /// <summary>The reference drawn.</summary>
        [Setting(Role = R.Structural)] public string Reference;
        /// <summary>Its weight (the weights need not add up to 1).</summary>
        [Setting("Reference weight", Min = 0)] public double Weight = 1;
    }

    /// <summary>The settings of a paced line (<see cref="PacedLine"/>): an indexing line of positions with stations fed at
    /// line side.</summary>
    [Serializable]
    public sealed class PacedLineSettings : ElementSettings
    {
        /// <summary>The line's positions (pitches).</summary>
        [Setting("Line positions", Min = 2)] public int Positions = 5;
        /// <summary>The time between indexes (required).</summary>
        [Setting("Takt")] public SamplerSettings Takt = SamplerSettings.Constant(1);
        /// <summary>The label with the entry number given to vehicles without one (empty = none).</summary>
        [Setting(Role = R.Structural)] public string SequenceLabel = "vehicle";
        /// <summary>Fitted parts become sub-items of the vehicle (off = consumed and dropped).</summary>
        public bool ComponentsToVehicle = true;
        /// <summary>Its stations (<c>stations[i]</c>).</summary>
        public List<LineStationSettings> Stations;
    }

    /// <summary>The settings of a resequencing bank (<see cref="ResequencingBuffer"/>): lanes that restore a planned
    /// sequence (an automotive selectivity bank).</summary>
    [Serializable, SettingGroupsOf(SettingGroups.Routing | SettingGroups.Admission | SettingGroups.Transport)]
    public sealed class ResequencingBufferSettings : ElementSettings
    {
        /// <summary>Its lanes, and the items each holds.</summary>
        [Setting("Lanes", Min = 1)] public int Lanes = 4;
        /// <summary>See <see cref="Lanes"/>.</summary>
        [Setting("Lane capacity", Min = 1)] public int LaneCapacity = 8;
        /// <summary>How an entering item picks its lane (<see cref="ResequencingLaneRule"/>).</summary>
        [Setting(Logic = L.Placement)] public ResequencingLaneRule LaneRule = ResequencingLaneRule.SequenceFit;
        /// <summary>How the front that leaves next is picked (<see cref="ResequencingReleaseRule"/>): the planned sequence or
        /// blocks of one group (colour sorting).</summary>
        [Setting(Logic = L.Order)] public ResequencingReleaseRule ReleaseRule = ResequencingReleaseRule.Sequence;
        /// <summary>With <c>releaseRule = GroupRuns</c>, the most items of one group released one after another while another
        /// group waits (a block size; 0 = no limit).</summary>
        [Setting("Max run (block size)", Min = 0, Logic = L.Order, LogicWhen = "releaseRule=GroupRuns")] public int MaxRun;
        /// <summary>The numeric label of the planned sequence.</summary>
        [Setting(Role = R.Structural, Logic = L.Order, Form = F.Label)] public string SequenceLabel = "seq";
        /// <summary>The label of the groups kept together (a colour; empty = none).</summary>
        [Setting(Role = R.Structural, Logic = L.Order, Form = F.Label)] public string GroupLabel = "";
        /// <summary>The first expected sequence number.</summary>
        [Setting("First sequence number", Logic = L.Order)] public double FirstSequence = 1;
        /// <summary>How long the oldest lane front may wait for the expected number (0 = until the bank is full).</summary>
        [Setting("Max wait for the next number", Units = "time", Min = 0, Logic = L.Order)] public double MaxWait;
        /// <summary>The time an item takes to roll from the bank's entry to a lane's front (a lane's length over its
        /// conveyor's speed): a front leaves only that long after it came in (0 = at once).</summary>
        [Setting("Lane travel time", Units = "time", Min = 0, Logic = L.Order)] public double LaneTravelTime;
        /// <summary>With <c>releaseRule = GroupRuns</c>, the items the bank holds before it starts a new run (a stock to sort
        /// from; 0 = it never waits). The run of the last group goes on below it; a full bank or a front past
        /// <c>maxWait</c> releases at once.</summary>
        [Setting("Min stock before a new run", Min = 0, Logic = L.Order, LogicWhen = "releaseRule=GroupRuns")] public int MinStock;
        /// <summary>An item that needs an empty lane takes the one empty the longest instead of the first (the lanes share
        /// the work).</summary>
        [Setting("Spread over empty lanes", Logic = L.Placement)] public bool SpreadEmptyLanes;
        /// <summary>The location of each place, lane by lane (a body store's compartments): a spatial carrier (its stacker
        /// crane) takes and brings each item there. Absent = the bank's own location.</summary>
        [Setting(Role = R.Structural)] public List<string> SlotNodes;
    }

    /// <summary>A station of a paced line (<c>stations[i]</c>).</summary>
    [Serializable]
    public sealed class LineStationSettings : SettingsGroup
    {
        /// <summary>Its name, also its input port (empty = <c>Station&lt;n&gt;</c>).</summary>
        [Setting(Role = R.Structural)] public string Name;
        /// <summary>The line position it works at.</summary>
        [Setting("Station position", Min = 0)] public int Position = 1;
        /// <summary>The label a part must share with the vehicle (empty = any part).</summary>
        [Setting(Role = R.Structural, Logic = L.Admission, Form = F.Label)] public string MatchLabel;
        /// <summary>The parts waiting at line side.</summary>
        [Setting("Parts at line side", Min = 1)] public int PortCapacity = 2;
        /// <summary>The line position where the line calls off its family (-1 = no call-off at the line).</summary>
        [Setting(Role = R.Structural)] public int CallOffPosition = -1;
        /// <summary>What is fitted / called off (absent = one piece; an empty name = the station's).</summary>
        public CallOffFamilySettings Family;
        /// <summary>The station fits parts from its port (off = a work-only station: it never waits for parts).</summary>
        [Setting("Fits parts")] public bool FitsParts = true;
        /// <summary>The work on each vehicle that reaches the station (its family's condition applies; absent = none): the
        /// line indexes only once every station's work is done.</summary>
        [Setting("Work time")] public SamplerSettings WorkTime;
        /// <summary>The operators of that work (a team; absent = the work needs none).</summary>
        public TaskUseSettings ProcessBy;
        /// <summary>Where its operators work (a location of the model; empty = the line's location): spatial members walk
        /// there, beside the station's pitch.</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public string WorkLocation;
    }

    /// <summary>The settings of a sequencing station (<see cref="SequencingStation"/>): it fills carriers with the pieces of
    /// its orders in sequence (orders by port <c>orders</c>, pieces by port <c>pieces</c>, served orders out by port
    /// <c>orders</c>).</summary>
    [Serializable, SettingGroupsOf(SettingGroups.Flow | SettingGroups.Process)]
    public sealed class SequencingStationSettings : ElementSettings
    {
        /// <summary>The slots of a carrier (a carrier's own <see cref="CapacityLabel"/> wins).</summary>
        [Setting("Slots per carrier", Min = 1)] public int CarrierCapacity = 9;
        /// <summary>The orders of a lot (0 = the carrier capacity).</summary>
        [Setting("Orders per lot (0 = carrier capacity)", Min = 0)] public int LotSize;
        /// <summary>The orders waiting (-1 = unbounded).</summary>
        [Setting("Order buffer capacity (-1 = unbounded)", Logic = L.None)] public int OrderCapacity = -1;
        /// <summary>The pieces in stock (0 = on demand, -1 = an unbounded buffer).</summary>
        [Setting("Piece stock (0 = on demand, -1 = unbounded)")] public int PieceStock;
        /// <summary>A partial carrier starts when its oldest order has waited this long (0 = off).</summary>
        [Setting("Max wait of the oldest order (0 = off)", Units = "time", Min = 0, Logic = L.Order)] public double OldestOrderMaxWait;
        /// <summary>A carrier waits until it is full.</summary>
        public bool WaitForFullCarrier = true;
        /// <summary>The pieces take their order's labels.</summary>
        [Setting(Logic = L.None)] public bool CopyOrderLabels = true;
        /// <summary>The labels of a carrier's capacity, an order's reference, the piece field the reference matches, the
        /// order's call-off time and its vehicle.</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public string CapacityLabel = "capacity", ReferenceLabel = "reference", PieceField = "sku",
                                                     OrderTimeLabel = "callOffTime", VehicleLabel = "vehicle";
        /// <summary>The orders it serves (an expression over the order; absent = those with a reference).</summary>
        [Setting(Role = R.Structural, Logic = L.Admission, Form = F.Expression, Context = "sequencing")] public string Applies;
        /// <summary>What its operator is taken for: a whole carrier or each piece.</summary>
        [Setting(Logic = L.Resources)] public SequencingOperatorScope OperatorScope = SequencingOperatorScope.Carrier;
        /// <summary>The times to prepare a carrier, pick a piece, the extra time, place it, between pieces and to close the
        /// carrier (absent = 0).</summary>
        [Setting("Prepare time")] public SamplerSettings PrepareTime;
        /// <summary>Pick time.</summary>
        [Setting("Pick time")] public SamplerSettings PickTime;
        /// <summary>Extra time.</summary>
        [Setting("Extra time")] public SamplerSettings ExtraTime;
        /// <summary>Place time.</summary>
        [Setting("Place time")] public SamplerSettings PlaceTime;
        /// <summary>Gap time.</summary>
        [Setting("Gap time")] public SamplerSettings GapTime;
        /// <summary>Close time.</summary>
        [Setting("Close time")] public SamplerSettings CloseTime;
    }

    /// <summary>The settings of a storage (<see cref="SimuLean.Storage.StorageSystem"/>): lanes of positions, slotting
    /// policies, physical dimensions, put-away by its transport team, pass-through release; with <c>reserveExit</c> a
    /// retrieval starts only with a place reserved where its routing sends it, and is carried there.</summary>
    [Serializable, SettingGroupsOf(SettingGroups.Flow | SettingGroups.ReserveExit)]
    public sealed class StorageSystemSettings : ElementSettings
    {
        /// <summary>Its lanes (<c>lanes[i]</c>).</summary>
        public List<StorageLaneSettings> Lanes;
        /// <summary>Lanes laid out as grids (<c>laneGrids[i]</c>): a block of stacks, a ship's bays and rows — one record for
        /// hundreds of lanes, added after <see cref="Lanes"/>.</summary>
        public List<StorageLaneGridSettings> LaneGrids;
        /// <summary>Every lane without a node gets a point of the model at its own position (<c>lane:&lt;storage&gt;:&lt;lane&gt;</c>),
        /// so its moves by a team travelling by axes or in straight lines go to the lane — no node per lane to place.</summary>
        [Setting(Role = R.Structural)] public bool LanePoints;
        /// <summary>Its reference point (distances of ClosestSpot).</summary>
        [Setting(Role = R.Structural)] public double RefX, RefY, RefZ;
        /// <summary>Loads are checked against each lane's slot room by their size labels.</summary>
        public bool PhysicalDimensions;
        /// <summary>A load waits at the storage's location until its Transport team puts it away.</summary>
        public bool PutAwayByTransport;
        /// <summary>Pass-through: loads are released to the output after <see cref="MinimumDwellTime"/>.</summary>
        [Setting(Logic = L.Order)] public bool ReleaseAfterDwell;
        /// <summary>The item labels of a load's length, width and height.</summary>
        [Setting(Role = R.Structural)] public string LengthLabel = SimuLean.Storage.StorageSystem.DefaultLengthLabel,
                                                      WidthLabel = SimuLean.Storage.StorageSystem.DefaultWidthLabel,
                                                      HeightLabel = SimuLean.Storage.StorageSystem.DefaultHeightLabel;
        /// <summary>The policy that places a load and the one that relocates it (absent: none / the location policy).</summary>
        [Setting(Role = R.Choice, Choices = new[] { "FirstAvailable", "ClosestSpot", "Random", "DedicatedBySku", "Score" }, Logic = L.Placement, LogicDefaultValue = "FirstAvailable")] public string LocationPolicy, RelocationPolicy;
        /// <summary>Score: the score of a candidate lane for a load (the highest wins; <c>lane.x</c>, <c>top.x</c>, the load's labels).</summary>
        [Setting(Role = R.Expression, Logic = L.Placement, Context = "storageScore", LogicWhen = "locationPolicy=Score")] public string PlacementScore;
        /// <summary>A programmatic retrieval takes the matching load whose lane scores highest (empty = the stock's order).</summary>
        [Setting(Role = R.Expression, Logic = L.Placement, Context = "storageScore")] public string RetrievalScore;
        /// <summary>A lane is a candidate for a load (its put-away, a blocker re-homed) only when this holds (not 0):
        /// <c>lane.level == item.level</c> keeps loads on their level. Empty = every lane that can take it.</summary>
        [Setting(Role = R.Expression, Logic = L.Placement, Context = "storageScore")] public string PlacementFilter;
        /// <summary>Lane fields written on a load as labels when it is placed in a lane (<c>level</c>, a lane property such as
        /// <c>aisle</c>): its later routing and the placement filter read them. Not a name the load has itself (<c>id</c>,
        /// <c>type</c>, a size or the sequence label).</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public List<string> LaneLabels;
        /// <summary>A pull of its published stock takes, among the loads matching the puller's query, the one whose lane
        /// scores highest by <see cref="RetrievalScore"/> measured from the puller's location (ties: the query's or the
        /// list's order). Off: the list's order chooses.</summary>
        [Setting(Logic = L.Placement)] public bool ScorePulls;
        /// <summary>Its I/O points (<c>ioNodes[i]</c>: <c>node</c>, <c>side</c>); none = its location.</summary>
        public List<StorageIoNodeSettings> IoNodes;
        /// <summary>The load label naming the side of its I/O node.</summary>
        [Setting(Role = R.Structural)] public string IoSideLabel = SimuLean.Storage.StorageSystem.DefaultIoSideLabel;
        /// <summary>Carriers bring loads straight to their lane and collect retrieved ones there.</summary>
        [Setting(Logic = L.Placement)] public bool DeliverToLane;
        /// <summary>The loads waiting at the inbound point (put-away by transport).</summary>
        [Setting("Loads waiting at the inbound point", Min = 1)] public int InboundCapacity = 1;
        /// <summary>The inbound capacity counts at each I/O node (a level's in-buffer waits for its own shuttle only).</summary>
        [Setting("Inbound capacity per I/O node")] public bool InboundPerIoNode;
        /// <summary>The minimum time a load stays before it is released (pass-through).</summary>
        [Setting("Minimum dwell time before a load is released (pass-through)", Units = "time", Min = 0)] public double MinimumDwellTime;
        /// <summary>DedicatedBySku: the lane of each SKU (<c>dedicatedSkuMappings[i]</c>).</summary>
        [Setting(Logic = L.Placement)] public List<SkuLaneSettings> DedicatedSkuMappings;
        /// <summary>The data table of its stock at time 0 (empty = it starts empty): one row per load, in the lane its
        /// <see cref="ContentsLaneColumn"/> names, stacked by <see cref="ContentsPositionColumn"/>; the other columns are labels.
        /// A study varies it with files as levels (<c>Owner.contentsFrom=A.csv|B.csv</c>: each file becomes the run's table).</summary>
        [Setting(Role = R.File)] public string ContentsFrom;
        /// <summary>The columns of the contents table giving a load's lane id, its position in the lane (1 = stored first:
        /// the bottom tier, the far end of a Lifo lane; absent column = the row order), its item type and its label records
        /// (<c>name=value; name=value</c>; absent column = none).</summary>
        [Setting(Role = R.Structural)] public string ContentsLaneColumn = SimuLean.Storage.StorageContents.DefaultLaneColumn,
                                                      ContentsPositionColumn = SimuLean.Storage.StorageContents.DefaultPositionColumn,
                                                      ContentsTypeColumn = SimuLean.Storage.StorageContents.DefaultTypeColumn,
                                                      ContentsLabelsColumn = SimuLean.Storage.StorageContents.DefaultLabelsColumn;
        /// <summary>Its work sequence: the data table of its steps (columns <c>member</c>, <c>kind</c> = retrieve | store |
        /// relocate | pause, <c>seq</c>, <c>id</c>, <c>lane</c>, <c>time</c>), each member of its transport team working its
        /// own steps in order; empty = none.</summary>
        [Setting(Role = R.Structural, Logic = L.Order)] public string WorkSequence;
        /// <summary>The load label a step's <c>id</c> names.</summary>
        [Setting(Role = R.Structural)] public string SequenceLabel = SimuLean.Storage.StorageSystem.DefaultSequenceLabel;
        /// <summary>Dual cycling: after a retrieve a member takes a store whose load is there, so its trip back is loaded.</summary>
        [Setting(Logic = L.Order, LogicWhen = "workSequence!=")] public bool DualCycle;
        /// <summary>A member whose next sequence step must wait before it starts waits where that step starts: it travels
        /// there empty at once, then waits (STARVED_VEHICLE). Off: it waits where it is.</summary>
        [Setting("Approach the next step while waiting", Logic = L.Resources, LogicWhen = "workSequence!=")] public bool ApproachBeforeStart;
        /// <summary>Each member's next store loads asked for ahead from <see cref="LookAheadFrom"/> (0 = none).</summary>
        [Setting("Store loads asked for ahead per member", Min = 0)] public int LookAhead;
        /// <summary>The storages a look-ahead retrieves the store loads from (names).</summary>
        [Setting(Role = R.Structural)] public List<string> LookAheadFrom;
        /// <summary>A list (id or name) its stock is advertised in while its output stays a connection: what a pull or a
        /// call takes is retrieved and delivered through the output, its caller named in <see cref="CallerLabel"/>; empty =
        /// none (a storage that pushes to a list publishes through that instead).</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public string PublishTo;
        /// <summary>The load label that receives the name of the element that pulled or called it (<see cref="PublishTo"/>);
        /// empty = none.</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public string CallerLabel = SimuLean.Storage.StorageSystem.DefaultCallerLabel;
    }

    /// <summary>A SKU's dedicated lane (<c>dedicatedSkuMappings[i]</c>).</summary>
    [Serializable]
    public sealed class SkuLaneSettings : SettingsGroup
    {
        /// <summary>The SKU and the id of its lane.</summary>
        [Setting(Role = R.Structural)] public string Sku, Lane;

        /// <summary>A record of the given values.</summary>
        public static SkuLaneSettings Of(string sku, string lane) => new SkuLaneSettings { Sku = sku, Lane = lane };
    }

    /// <summary>An I/O point of a storage (<c>ioNodes[i]</c>): a node and its side tag.</summary>
    [Serializable]
    public sealed class StorageIoNodeSettings : SettingsGroup
    {
        /// <summary>The network node.</summary>
        [Setting(Role = R.Structural)] public string Node;
        /// <summary>Its side tag (a load whose side label has this value comes in and goes out here).</summary>
        [Setting(Role = R.Structural)] public string Side;

        /// <summary>A record of the given values.</summary>
        public static StorageIoNodeSettings Of(string node, string side = null) => new StorageIoNodeSettings { Node = node, Side = side };
    }

    /// <summary>A grid of lanes of a storage (<c>laneGrids[i]</c>): <see cref="CountX"/> × <see cref="CountZ"/> lanes from the
    /// first lane's position (<see cref="X"/>, <see cref="Y"/>, <see cref="Z"/>), <see cref="PitchX"/> / <see cref="PitchZ"/>
    /// apart along the grid's own axes — the model's X and Z turned by <see cref="Yaw"/> degrees about the vertical (as a scene
    /// object's yaw). Lane ids from <see cref="Pattern"/>: <c>{x}</c> / <c>{z}</c> = the lane's 1-based column / row, <c>{x:2}</c>
    /// zero-padded to 2 digits (e.g. <c>B{z:2}R{x:2}D</c>).</summary>
    [Serializable]
    public sealed class StorageLaneGridSettings : SettingsGroup
    {
        /// <summary>The lane id pattern (default <c>{x}_{z}</c>; ids must be unique in the storage).</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public string Pattern = "{x}_{z}";
        /// <summary>The first lane's position (m).</summary>
        [Setting(Role = R.Structural)] public double X, Y, Z;
        /// <summary>Lanes along the grid's x and z.</summary>
        [Setting(Role = R.Structural)] public int CountX = 1, CountZ = 1;
        /// <summary>Distance between neighbouring lanes along x and z (m).</summary>
        [Setting(Role = R.Structural)] public double PitchX, PitchZ;
        /// <summary>Levels of lanes stacked up the grid (a multi-level rack; <c>{y}</c> in the pattern when more than one).</summary>
        [Setting(Role = R.Structural)] public int CountY = 1;
        /// <summary>Height between neighbouring levels (m).</summary>
        [Setting(Role = R.Structural)] public double PitchY;
        /// <summary>The level of the grid's first lanes (<c>lane.level</c>; the next ones count up).</summary>
        [Setting(Role = R.Structural)] public int Level = 1;
        /// <summary>Named values every lane of the grid takes (<c>aisle=2, side=L</c>; read as <c>lane.aisle</c>).</summary>
        [Setting(Role = R.Structural)] public string Properties;
        /// <summary>The grid's turn about the vertical, in degrees (0 = along the model's X and Z).</summary>
        [Setting(Role = R.Structural)] public double Yaw;
        /// <summary>The loads each lane holds.</summary>
        [Setting("Lane capacity", Min = 1)] public int Capacity = 1;
        /// <summary>Which load can be taken out (Direct = any; Fifo / Lifo = a lane's first / last in).</summary>
        [Setting(Logic = L.Placement)] public SimuLean.Storage.AccessDiscipline Access = SimuLean.Storage.AccessDiscipline.Direct;
        /// <summary>Whether a lane mixes SKUs.</summary>
        [Setting(Logic = L.Placement)] public SimuLean.Storage.SkuConstraint Sku = SimuLean.Storage.SkuConstraint.Mixed;
    }

    /// <summary>A lane of a storage (<c>lanes[i]</c>).</summary>
    [Serializable]
    public sealed class StorageLaneSettings : SettingsGroup
    {
        /// <summary>Its id.</summary>
        [Setting(Role = R.Structural)] public string Id;
        /// <summary>Its position (m).</summary>
        [Setting(Role = R.Structural)] public double X, Y, Z;
        /// <summary>The loads it holds.</summary>
        [Setting("Lane capacity", Min = 1)] public int Capacity = 1;
        /// <summary>Which load can be taken out (Direct = any; Fifo / Lifo = a lane's first / last in).</summary>
        [Setting(Logic = L.Placement)] public SimuLean.Storage.AccessDiscipline Access = SimuLean.Storage.AccessDiscipline.Direct;
        /// <summary>Whether a lane mixes SKUs.</summary>
        [Setting(Logic = L.Placement)] public SimuLean.Storage.SkuConstraint Sku = SimuLean.Storage.SkuConstraint.Mixed;
        /// <summary>Its network node (absent = none).</summary>
        [Setting(Role = R.Structural)] public string Node;
        /// <summary>Its level in a multi-level rack (<c>lane.level</c>; 0 = none).</summary>
        [Setting(Role = R.Structural)] public int Level;
        /// <summary>Its named values (<c>aisle=2, side=L</c>; read as <c>lane.aisle</c>).</summary>
        [Setting(Role = R.Structural)] public string Properties;
        /// <summary>The clear room of one position, across, high and along the lane (0 = no limit; physical dimensions).</summary>
        [Setting("Slot width", Units = "m", Min = 0)] public double SlotWidth;
        /// <summary>Slot height (m).</summary>
        [Setting("Slot height", Units = "m", Min = 0)] public double SlotHeight;
        /// <summary>Slot length (m).</summary>
        [Setting("Slot length", Units = "m", Min = 0)] public double SlotLength;

        /// <summary>A lane (in code).</summary>
        public static StorageLaneSettings Of(string id, double x, double y, double z, int capacity,
                                             SimuLean.Storage.AccessDiscipline access = SimuLean.Storage.AccessDiscipline.Direct,
                                             SimuLean.Storage.SkuConstraint sku = SimuLean.Storage.SkuConstraint.Mixed, string node = null,
                                             double slotWidth = 0, double slotHeight = 0, double slotLength = 0)
            => new StorageLaneSettings
            {
                Id = id, X = x, Y = y, Z = z, Capacity = capacity, Access = access, Sku = sku,
                Node = string.IsNullOrEmpty(node) ? null : node, SlotWidth = slotWidth, SlotHeight = slotHeight, SlotLength = slotLength,
            };
    }

    /// <summary>The settings of a picking station (<see cref="PickingStation"/>): it picks the SKUs of each order from its stock into the order's container.</summary>
    [Serializable, SettingGroupsOf(SettingGroups.Flow | SettingGroups.Process | SettingGroups.Setup | SettingGroups.ReserveExit)]
    public sealed class PickingStationSettings : ElementSettings
    {
        /// <summary>-1 = unbounded.</summary>
        [Setting("Stock buffer capacity", Min = -1)] public int StockCapacity = -1;
        /// <summary>Send what is left in a container back by the returns port; default true.</summary>
        public bool ReturnLeftovers = true;
        /// <summary>The routing of the returns port among its returns destinations (its <c>ReturnsOutput</c> connections, in
        /// connection order; absent = the first that can take the container), as an element's <c>outputStrategy</c>: a source
        /// container goes back by the routing its own content decides (<c>item.content</c>), with no router element after it.</summary>
        public OutputStrategySettings ReturnsStrategy;
        /// <summary>Read the pick list from the container's labels; default true.</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public bool UseContainerLabels = true;
        /// <summary>The pick list table and its order-key column.</summary>
        [Setting(Role = R.Structural)] public string PickTable, KeyColumn;
        /// <summary>The sku column, qty column, container key label and label prefix.</summary>
        [Setting(Role = R.Structural)] public string SkuColumn = "sku", QtyColumn = "qty", ContainerKeyLabel = "order_id", LabelPrefix = "pick_";
        /// <summary>The fallback pick list (<c>staticPickList[i]</c>: <c>sku</c>, <c>qty</c>).</summary>
        public List<PickListEntrySettings> StaticPickList;
        /// <summary>Service time.</summary>
        [Setting("Service time")] public SamplerSettings DelayStrategy;
        /// <summary>Goods-to-person: the stock port receives source containers holding stock of several SKUs on their labels.</summary>
        public bool SourceContainers;
        /// <summary>Its transport (<c>transportBy</c>) carries the order containers to its next elements too (the default);
        /// off, they leave by a plain link and the team carries only what leaves by the returns port (the source containers).</summary>
        [Setting(Logic = L.None)] public bool TransportOrders = true;
        /// <summary>Source containers called and not presented yet, at most (0 = it calls none: what comes, comes): for the
        /// lines no container present or called holds a SKU of, the station calls one from <see cref="CallFrom"/> for
        /// <see cref="CallTo"/>. A call needs no free place at <see cref="CallTo"/>: the containers beyond the approach
        /// cells' capacity wait, on their carriers, on the network before it.</summary>
        [Setting(Logic = L.None)] public int CallAhead;
        /// <summary>Waiting orders (in <see cref="WaitingOrders"/>) whose lines are called ahead after the current one's.</summary>
        [Setting(Logic = L.None)] public int CallOrdersAhead = 1;
        /// <summary>Orders held open at once (source-container mode): 1 = one order at a time; more = a put wall of that many
        /// order containers, each line of any of them picked from the source containers present, each order leaving when its
        /// last line is picked.</summary>
        [Setting("Orders open at once", Min = 1, Logic = L.None,
                 Description = "Orders the station holds open at once (a put wall of order containers); 1 = one order at a time.")]
        public int OpenOrders = 1;
        /// <summary>Which open order a line is picked for next (with several open orders).</summary>
        [Setting(Logic = L.Order, LogicDefault = "OldestOrder", LogicWhen = "openOrders!=|1",
                 Description = "Which open order a line is picked for next: the oldest, or the one nearest completion.")]
        public OpenOrderRule OpenOrderRule = OpenOrderRule.OldestOrder;
        /// <summary>The order label naming its cell 0..openOrders-1 (several open orders); empty = the lowest free cell.</summary>
        [Setting(Role = R.Structural, Logic = L.Placement, Form = F.Label, LogicWhen = "openOrders!=|1",
                 Description = "The order label that names its cell (0, 1…): an order enters only while that cell is free. Empty = the lowest free cell.")]
        public string CellLabel = "";
        /// <summary>Several open orders: the element downstream (the queue complete orders wait in) until whose exit a complete
        /// order keeps its cell, counted among the open orders; empty = the cell frees as the order leaves the station.</summary>
        [Setting(Role = R.Structural, Logic = L.None, LogicWhen = "openOrders!=|1",
                 Description = "Several open orders: the element downstream (the queue complete orders wait in for a packer) until whose exit a complete order keeps its cell and counts as open. Empty = the cell frees as the order leaves.")]
        public string HoldCellUntil = "";
        /// <summary>A source's stock of SKU X also counts its sub-items of type X (moved whole into the order first).</summary>
        [Setting("Source stock counts its sub-items", Logic = L.None,
                 Description = "A source container's stock of a SKU also counts the pieces it carries of that type (a batch tote); a line moves them into the order first.")]
        public bool SubItemStock;
        /// <summary>Each order line (its turn and pick; source-container mode) takes the station's process resources
        /// (<c>processBy</c>): asked when the line can start, held for it, released when it ends.</summary>
        [Setting("Order lines take the process resources", Logic = L.Resources, LogicWhen = "sourceContainers=true",
                 Description = "Source containers: each order line (its turn and pick) asks the station's process resources (processBy), holds them for the line and releases them after it; the order's own process asks them as always. Off = only the order's process takes them.")]
        public bool LineResources;
        /// <summary>The list its containers are published to (a storage's stock list).</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public string CallFrom;
        /// <summary>The element the called containers are delivered to (its first approach cell; it pulls from
        /// <see cref="CallFrom"/> and then receives only what is called).</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public string CallTo;
        /// <summary>The element where its orders wait (a queue in front of it): their lines are called ahead. Empty = the
        /// current order only.</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public string WaitingOrders;
        /// <summary>A source's stock of SKU X is its label prefix + X; its presented face; a line's face label prefix + X.</summary>
        [Setting(Role = R.Structural)] public string StockLabelPrefix = PickingStation.DefaultStockLabelPrefix, FaceLabel = PickingStation.DefaultFaceLabel,
                                                      FaceLabelPrefix = PickingStation.DefaultFaceLabelPrefix;
        /// <summary>Faces of a source container (a turn step goes to the next face).</summary>
        [Setting("Faces of a source container", Min = 1)] public int Faces = 4;
        /// <summary>Time per turn step (a quarter turn with 4 faces).</summary>
        [Setting("Turn time per step between faces", Units = "time", Min = 0)] public double FaceTurnTime;
        /// <summary>Time added once to every turn.</summary>
        [Setting("Fixed time of a turn", Units = "time", Min = 0)] public double FaceTurnBaseTime;
        /// <summary>Time of one order line's pick (source-container mode); absent = 0.</summary>
        [Setting("Time per order line")] public SamplerSettings LineTime;
    }

    /// <summary>A label and the value an item must have for it (a MultiLabel admission's <c>multiLabelPairs[i]</c>): a value
    /// that reads as a number (<c>2,5</c> = 2.5) matches a numeric label, else a text label.</summary>
    [Serializable]
    public sealed class LabelValueSettings : SettingsGroup
    {
        /// <summary>The label.</summary>
        [Setting(Role = R.Structural)] public string Label;
        /// <summary>The value (a number or a text).</summary>
        [Setting(Role = R.Structural)] public string Value;

        /// <summary>A record of the given values.</summary>
        public static LabelValueSettings Of(string label, string value) => new LabelValueSettings { Label = label, Value = value };
    }

    /// <summary>A line of a picking station's fallback pick list (<c>staticPickList[i]</c>): a SKU and its quantity (0 = none).</summary>
    [Serializable]
    public sealed class PickListEntrySettings : SettingsGroup
    {
        /// <summary>The SKU.</summary>
        [Setting(Role = R.Structural)] public string Sku;
        /// <summary>Pick quantity; default 1.</summary>
        [Setting("Pick quantity", Min = 0)] public int Qty = 1;

        /// <summary>A record of the given values.</summary>
        public static PickListEntrySettings Of(string sku, int qty) => new PickListEntrySettings { Sku = sku, Qty = qty };
    }

    /// <summary>The settings of an assembly station (<see cref="AssemblyStation"/>): tasks with precedences, materials and workers.</summary>
    [Serializable, SettingGroupsOf(SettingGroups.Flow | SettingGroups.Process | SettingGroups.Setup)]
    public sealed class AssemblyStationSettings : ElementSettings
    {
        /// <summary>The workers that take its tasks.</summary>
        [Setting("Workers", Min = 1)] public int WorkerCount = 1;
        /// <summary>The material buffer (-1 = unbounded).</summary>
        [Setting("Material buffer capacity", Min = -1)] public int StockCapacity = -1;
        /// <summary>The precedence network: one record per task.</summary>
        public List<AssemblyTaskSettings> Tasks;
        /// <summary>The data table with one task per row, instead of <see cref="Tasks"/> (<see cref="AssemblyTaskTable"/>: its columns).</summary>
        [Setting(Role = R.Structural)] public string TasksTable;
        /// <summary>Which task goes first where several wait for the same people or equipment, at equal priority.</summary>
        [Setting("Rule for the turns of the tasks", Logic = L.Order, LogicDefaultValue = "Declared")] public TaskRule TaskRule;
        /// <summary>The tasks in the order of their turns, by id: <c>first &gt; second &gt; third</c>. Those it leaves out go after, by the rule.</summary>
        [Setting("Order of the tasks", Role = R.Order, Logic = L.Order)] public string TaskOrder;
        /// <summary>Multiplies every task's time, drawn for each task (absent = 1): how far from the plan the works go.</summary>
        [Setting("Task time factor")] public SamplerSettings TaskTimeFactor;
        /// <summary>Multiplies the time of all the tasks of a job by one value, drawn once for each job (absent = 1): the delays that the works have in common.</summary>
        [Setting("Works time factor")] public SamplerSettings WorksTimeFactor;
    }

    /// <summary>One task of an assembly station (<c>tasks[i]</c>).</summary>
    [Serializable]
    public sealed class AssemblyTaskSettings : SettingsGroup
    {
        /// <summary>Its id (unique in the station).</summary>
        [Setting(Role = R.Structural)] public string Id;
        /// <summary>The ids of the tasks it follows: it starts once they have ended.</summary>
        [Setting(Role = R.Structural)] public List<string> Predecessors;
        /// <summary>Its other relations: with a time between, an overlap, or on the other's start or its own end.</summary>
        public List<TaskRelationSettings> Relations;
        /// <summary>The model time before which it does not start (0 = none).</summary>
        [Setting("Earliest start of a task", Units = "time", Min = 0)] public double NotBefore;
        /// <summary>The model time before which it does not end (0 = none).</summary>
        [Setting("Earliest end of a task", Units = "time", Min = 0)] public double EndNotBefore;
        /// <summary>Where its resources work: a network node or a travel matrix's location (absent = at the station).</summary>
        [Setting(Role = R.Structural)] public string At;
        /// <summary>The materials it consumes.</summary>
        public List<MaterialSettings> Materials;
        /// <summary>Task priority.</summary>
        [Setting("Task priority", Logic = L.Order)] public int Priority;
        /// <summary>The task's time (absent = no time).</summary>
        [Setting("Task duration")] public SamplerSettings Duration;
        /// <summary>Its own resource use and per-task settings): its requirements, priority, preemption, acquisition
        /// order and max wait; what it does not set is the station's process use.</summary>
        public TaskUseSettings ProcessBy;
        /// <summary>What shared equipment brings it load by load (a crane, a hoist): a record for each kind.</summary>
        public List<TaskLoadSettings> Loads;
        /// <summary>The share of its work done before the run, 0 to 1: its duration is the time of the rest, and the loads of that
        /// share are there (a run that starts from the present sets it).</summary>
        [Setting("Share of a task done before the run", Min = 0, Max = 1)] public double DoneBefore;

        /// <summary>A task (in code): its id, duration, priority, the tasks it follows and its materials (<c>sku:qty</c>).</summary>
        public static AssemblyTaskSettings Of(string id, SamplerSettings duration, int priority = 0, IEnumerable<string> predecessors = null,
                                              params string[] materials)
        {
            var t = new AssemblyTaskSettings { Id = id, Duration = duration, Priority = priority };
            if (predecessors != null) t.Predecessors = new List<string>(predecessors);
            foreach (string m in materials ?? new string[0])
            {
                int sep = m.LastIndexOf(':');
                (t.Materials = t.Materials ?? new List<MaterialSettings>()).Add(new MaterialSettings
                {
                    Sku = sep > 0 ? m.Substring(0, sep) : m,
                    Qty = sep > 0 ? int.Parse(m.Substring(sep + 1), System.Globalization.CultureInfo.InvariantCulture) : 1,
                });
            }
            return t;
        }
    }

    /// <summary>Loads of an assembly task (<c>tasks[i].loads[j]</c>, <see cref="AssemblyLoadSpec"/>): equipment asked for load by load
    /// and free between two.</summary>
    [Serializable]
    public sealed class TaskLoadSettings : SettingsGroup
    {
        /// <summary>The team that brings them (required).</summary>
        [Setting(Role = R.Structural, Logic = L.Resources)] public string Team;
        /// <summary>Its members that one load takes.</summary>
        [Setting("Members for a load", Min = 1, Logic = L.Resources)] public int Members = 1;
        /// <summary>How many loads, spread evenly over the work: it waits at the share k / count until load k (from 0) is there.</summary>
        [Setting("Loads of a task", Min = 1)] public int Count = 1;
        /// <summary>The time of each load, drawn for each one.</summary>
        [Setting("Time of a load")] public SamplerSettings Time;
        /// <summary>The priority of its requests, an expression (absent = that of the task's requests).</summary>
        [Setting(Role = R.Expression, Logic = L.Resources, Context = "priority", LogicDefaultValue = "1")] public string Priority;
    }

    /// <summary>A relation of a task with one it follows (<c>tasks[i].relations[j]</c>, <see cref="TaskRelation"/>).</summary>
    [Serializable]
    public sealed class TaskRelationSettings : SettingsGroup
    {
        /// <summary>The id of the task it follows.</summary>
        [Setting(Role = R.Structural)] public string Task;
        /// <summary>Which end of the other lets which end of this one be.</summary>
        [Setting(Logic = L.None)] public TaskRelationType Type;
        /// <summary>The time after it; below zero, an overlap with the end of the other's work.</summary>
        [Setting("Time after the related task", Units = "time")] public double Lag;
    }

    /// <summary>A material a task consumes (<c>tasks[i].materials[j]</c>).</summary>
    [Serializable]
    public sealed class MaterialSettings : SettingsGroup
    {
        /// <summary>The SKU.</summary>
        [Setting(Role = R.Structural)] public string Sku;
        /// <summary>Material quantity; default 1.</summary>
        [Setting("Material quantity", Min = 1)] public int Qty = 1;
    }

    /// <summary>The settings of an erection dock (<see cref="SimuLean.Naval.ErectionDock"/>): hull blocks erected in sequence or by precedence.</summary>
    [Serializable, SettingGroupsOf(SettingGroups.Flow | SettingGroups.Process | SettingGroups.Setup)]
    public sealed class ErectionDockSettings : ElementSettings
    {
        /// <summary>Erection fronts; default 1.</summary>
        [Setting("Erection fronts", Min = 1)] public int Capacity = 1;
        /// <summary>Blocks per hull.</summary>
        [Setting("Blocks per hull", Min = 0)] public int ExpectedBlocks;
        /// <summary>Erection rule (<see cref="SimuLean.Naval.ErectionDock.ErectionRule"/>).</summary>
        [Setting(Logic = L.Order, LogicDefault = "Sequence")] public SimuLean.Naval.ErectionDock.ErectionRule ErectionRule = SimuLean.Naval.ErectionDock.ErectionRule.Sequence;
        /// <summary>The block label, sequence label, predecessors label and ship name.</summary>
        [Setting(Role = R.Structural)] public string BlockLabel, SequenceLabel, PredecessorsLabel, ShipName;
        /// <summary>Service time.</summary>
        [Setting("Service time")] public SamplerSettings DelayStrategy;
    }

    // ── downtimes ────────────────────────────────────────────────────────

    /// <summary>
    /// The settings of a downtime (<see cref="DowntimeConfig.Settings"/>): one class
    /// for every kind (MtbfMttr, Shift, Periodic, Timetable) — a kind reads its own, the common ones (state, mode, blocking)
    /// and the repair crew (<c>repairBy</c>). A path its class does not declare fails when written, naming the closest ones.
    /// Null = not given: the generator's default (a failure's times <c>ExponentialMean 3600 / 300</c>, the
    /// mode and state of the generator, no end of a periodic stop).
    /// </summary>
    [Serializable]
    public sealed class DowntimeSettings : SettingsGroup
    {
        /// <summary>Whether it stops its targets at all (a study switches a downtime on / off: <c>downtime:Id.enabled</c>).
        /// Off, its generators are built but never started: no stop, its statistics 0.</summary>
        [Setting("Enabled")] public bool Enabled = true;
        /// <summary>The state an element is in while stopped (absent = the generator's: STOPPED, a shift's off-shift state).</summary>
        [Setting(Role = R.Structural)] public string StateName;
        /// <summary>How a stop takes the work in progress (absent = the generator's).</summary>
        [Setting(Logic = L.None)] public StopMode? Mode;
        /// <summary>Whether a stopped element refuses items (input) and holds its finished ones (output; absent = by the mode).</summary>
        [Setting("Block the input")] public bool? BlockInput;
        /// <summary>Block the output.</summary>
        [Setting("Block the output")] public bool? BlockOutput;

        /// <summary>MtbfMttr: the time to the next failure and to repair it (absent: ExponentialMean 3600 / 300), and the
        /// first failure's time (absent = drawn like the others).</summary>
        [Setting("Time to failure")] public SamplerSettings TimeToFailure;
        /// <summary>Time to repair.</summary>
        [Setting("Time to repair")] public SamplerSettings TimeToRepair;
        /// <summary>First failure.</summary>
        [Setting("First failure")] public SamplerSettings FirstFailure;
        /// <summary>MtbfMttr: the clock the time to failure runs on (absent = the generator's), the states that count as busy
        /// (Busy basis) and the failure's code.</summary>
        [Setting(Logic = L.None)] public SimuLean.Downtime.DowntimeBasis? Basis;
        /// <summary>Busy basis: the states that count as busy.</summary>
        [Setting(Role = R.Structural)] public List<string> BusyStates;
        /// <summary>The code of a failure.</summary>
        [Setting(Role = R.Structural)] public string FailureCode;

        /// <summary>Shift: the weekly pattern (<c>Mon-Fri 06:00-14:00</c>) and the holidays (dates).</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public string ShiftPattern;
        /// <summary>Shift: the dates without shifts.</summary>
        [Setting(Role = R.Structural)] public List<string> Holidays;
        /// <summary>Shift: dated extra working windows on top of the pattern (<c>2026-11-14 06:00-14:00</c>: a Saturday,
        /// overtime), also on a holiday.</summary>
        [Setting(Role = R.Structural)] public List<string> ExtraWindows;

        /// <summary>Periodic: the first stop (absent = 0), the period and the stop's duration (required), the time from which no
        /// stop starts (absent = never), whether stops may overlap and their code.</summary>
        [Setting("Periodic: first stop", Units = "time", Min = 0)] public double? PeriodicFirst;
        /// <summary>Periodic: period (time).</summary>
        [Setting("Periodic: period", Units = "time", Min = 0)] public double? PeriodicPeriod;
        /// <summary>Periodic: stop duration (time).</summary>
        [Setting("Periodic: stop duration", Units = "time", Min = 0)] public double? PeriodicDuration;
        /// <summary>Periodic: no stop from (time).</summary>
        [Setting("Periodic: no stop from", Units = "time", Min = 0)] public double? PeriodicUntil;
        /// <summary>Periodic: stops may overlap.</summary>
        [Setting("Periodic: stops may overlap")] public bool AllowOverlap;
        /// <summary>Periodic: the code of a stop.</summary>
        [Setting(Role = R.Structural)] public string PeriodicCode;

        /// <summary>Timetable: what overlapping intervals do (absent = Allow) and the intervals (<c>rows[i]</c>).</summary>
        [Setting(Logic = L.None)] public SimuLean.Downtime.OverlapPolicy? Overlap;
        /// <summary>The intervals of a timetable (<c>rows[i]</c>).</summary>
        public List<DowntimeIntervalSettings> Rows;
        /// <summary>Timetable read from a data table: the table, its columns (absent: start <c>start</c>, duration
        /// <c>duration</c>), the duration's scale, the rules per code and the target column's value of each target.</summary>
        [Setting(Role = R.Structural)] public string DataTable, TargetColumn, StartColumn, EndColumn, DurationColumn, CodeColumn, ReasonColumn;
        /// <summary>Table: duration scale; default 1.0.</summary>
        [Setting("Table: duration scale", Min = 0)] public double DurationScale = 1.0;
        /// <summary>Rules per code of a table's rows.</summary>
        [Setting(Logic = L.None)] public List<DowntimeCodeRuleSettings> CodeRules;
        /// <summary>The target column's value of each target.</summary>
        public List<DowntimeTargetKeySettings> TargetKeys;

        /// <summary>The crew that repairs a stop (absent = none).</summary>
        public RepairCrewSettings RepairBy;
    }

    /// <summary>An interval of a timetable downtime (<c>rows[i]</c>).</summary>
    [Serializable]
    public sealed class DowntimeIntervalSettings : SettingsGroup
    {
        /// <summary>The target's id (absent = every target of the downtime).</summary>
        [Setting(Role = R.Structural)] public string Target;
        /// <summary>The start: a model time or a date (<c>2026-03-02 06:00</c>, read by the model's calendar).</summary>
        [Setting(Role = R.Structural)] public string Start;
        /// <summary>The duration.</summary>
        [Setting(Role = R.Structural)] public double Duration;
        /// <summary>The state and mode (absent = the downtime's), the code and the reason.</summary>
        [Setting(Role = R.Structural)] public string State;
        /// <summary>The stop mode (absent = the downtime's).</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public StopMode? Mode;
        /// <summary>The interval's code and reason.</summary>
        [Setting(Role = R.Structural)] public string Code, Reason;

        /// <summary>An interval of <paramref name="target"/> (empty = every target).</summary>
        public static DowntimeIntervalSettings Of(string target, double start, double duration, string state = null, StopMode? mode = null,
                                                  string code = null, string reason = null)
            => new DowntimeIntervalSettings
            {
                Target = string.IsNullOrEmpty(target) ? null : target, Start = start.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                Duration = duration, State = string.IsNullOrEmpty(state) ? null : state, Mode = mode,
                Code = string.IsNullOrEmpty(code) ? null : code, Reason = string.IsNullOrEmpty(reason) ? null : reason,
            };
    }

    /// <summary>A rule of a downtime table's code (<c>codeRules[i]</c>; it was a record <c>code|state|mode|factor|ignore</c>):
    /// rows with the code take this state and mode, their duration times the factor, or are dropped.</summary>
    [Serializable]
    public sealed class DowntimeCodeRuleSettings : SettingsGroup
    {
        /// <summary>The code and the state its rows take.</summary>
        [Setting(Role = R.Structural)] public string Code, State;
        /// <summary>The stop mode (absent = the downtime's).</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public StopMode? Mode;
        /// <summary>Code: duration factor; default 1.0.</summary>
        [Setting("Code: duration factor", Min = 0)] public double Factor = 1.0;
        /// <summary>Drop the rows with this code.</summary>
        [Setting(Role = R.Structural)] public bool Ignore;
    }

    /// <summary>The value of a downtime table's target column for one target (<c>targetKeys[i]</c>; it was a record
    /// <c>key|elementId</c>).</summary>
    [Serializable]
    public sealed class DowntimeTargetKeySettings : SettingsGroup
    {
        /// <summary>The target column's value and the target (element id) it stands for.</summary>
        [Setting(Role = R.Structural)] public string Key, Target;

        /// <summary>A record of the given values.</summary>
        public static DowntimeTargetKeySettings Of(string key, string target) => new DowntimeTargetKeySettings { Key = key, Target = target };
    }

    /// <summary>A downtime's repair crew (<c>repairBy</c>): a repair is not preemptable unless it says so.</summary>
    [Serializable]
    public sealed class RepairCrewSettings : SettingsGroup
    {
        /// <summary>The resource team (by id or name).</summary>
        [Setting(Role = R.Structural, Logic = L.Resources)] public string Team;
        /// <summary>The kinds of members needed (records; absent = one member of the team).</summary>
        [Setting(Logic = L.Resources)] public List<RequirementSettings> Requirements;
        /// <summary>The priority of its requests: an expression (a number, or over the item and the element).</summary>
        [Setting(Role = R.Expression, Logic = L.Resources, Context = "priority", LogicDefaultValue = "1")] public string Priority;
        /// <summary>How a request of higher priority takes its members (<see cref="PreemptMode"/>).</summary>
        [Setting(Logic = L.Resources)] public PreemptMode Preemption = PreemptMode.None;
        /// <summary>Repair crew can be preempted.</summary>
        [Setting("Repair crew can be preempted", Logic = L.Resources)] public bool Preemptable;
        /// <summary>How the members are acquired (<see cref="AcquireOrder"/>).</summary>
        [Setting(Logic = L.Resources)] public AcquireOrder Acquire = AcquireOrder.AllAtOnce;
        /// <summary>The longest wait for the resources: a number or an expression (absent = no limit).</summary>
        [Setting(Role = R.Expression, Units = "time", Logic = L.Wait, Context = "maxWait", LogicDefaultValue = "0")] public string MaxWait;
        [Setting(Role = R.Choice, Choices = new[] { nameof(TimeoutAction.KeepWaiting), nameof(TimeoutAction.GiveUp) }, Logic = L.Wait, LogicDefaultValue = "KeepWaiting", LogicWhen = "maxWait!=|0")] public string OnTimeout;
    }
}
