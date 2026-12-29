using System;
using System.Collections.Generic;
using R = SimuLean.Serialization.SettingRole;
using L = SimuLean.Serialization.LogicSite;
using F = SimuLean.Serialization.LogicForm;

namespace SimuLean.Serialization
{
    /// <summary>
    /// A whole model as data: elements, connections, lists, resource teams, locations, downtimes and run settings.
    /// Extracted from a Unity scene or written in code, and rebuilt by the HeadlessModelFactory.
    /// </summary>
    [Serializable]
    public class SimulationConfig
    {
        /// <summary>The elements of the model.</summary>
        public List<ElementConfig> Elements { get; set; } = new List<ElementConfig>();
        /// <summary>The connections between its elements and lists.</summary>
        public List<ConnectionConfig> Connections { get; set; } = new List<ConnectionConfig>();
        /// <summary>The run length in model time units (also the default of a study's horizon).</summary>
        public double MaxSimulationTime { get; set; } = 5.0;

        /// <summary>
        /// When true, headless runs seed the model's SimContext with <see cref="Seed"/>,
        /// making every random stream reproducible (common random numbers).
        /// </summary>
        public bool UseFixedSeed { get; set; } = false;

        /// <summary>Master seed applied when <see cref="UseFixedSeed"/> is true.</summary>
        public int Seed { get; set; } = 12345;

        /// <summary>
        /// Warm-up period: at this simulation time every element's statistics are reset
        /// (<see cref="Element.ResetStatistics"/>), so results cover only the steady state.
        /// 0 = no warm-up.
        /// </summary>
        public double WarmupTime { get; set; } = 0.0;

        /// <summary>
        /// Calendar date of simulation time 0 (ISO or dd/MM/yyyy HH:mm, see
        /// <see cref="SimCalendar.TryParseDate"/>). Null/empty = <see cref="SimCalendar.Default"/>.
        /// </summary>
        public string StartDateTime { get; set; }

        /// <summary>Length of one simulation time unit in seconds (default 1).</summary>
        public double TimeUnitSeconds { get; set; } = 1.0;

        /// <summary>The model's holidays (dates): the shared working calendar — every shift of the
        /// model is off on them, on top of its own holidays (<see cref="SimContext.Holidays"/>).</summary>
        public List<string> Holidays { get; set; } = new List<string>();

        /// <summary>End condition (any elements): the run stops when the elements <see cref="StopAt"/>
        /// (ids or names: sinks, or e.g. the queues that hold the finished product) have received <see cref="StopAtCount"/>
        /// items between them (0 = off). <see cref="MaxSimulationTime"/> still caps the run.</summary>
        public List<string> StopAt { get; set; } = new List<string>();

        /// <summary>The model's own KPIs: <c>name = expression</c> records over the run's statistics
        /// (<see cref="SimuLean.Results.ModelKpis"/>; <c>availability = 1 - stat('Line', 'state:BREAKDOWN')</c>,
        /// <c>oee = availability * performance * quality</c>), reported as <c>model.kpi:name</c>.</summary>
        public List<string> Kpis { get; set; } = new List<string>();
        /// <summary>How KPIs show in the runtime interface and videos (<see cref="SimuLean.Results.Live.KpiDisplay"/>):
        /// <c>name: label="Jobs per hour" unit=/h format=N1 target=55 warn=50 better=higher</c>, where <c>name</c> is a
        /// KPI of <see cref="Kpis"/> or a metric path (<c>Exit.output</c>, <c>team:Ops.utilization</c>). Presentation only:
        /// no run reads them. Checked at build.</summary>
        public List<string> KpiDisplay { get; set; } = new List<string>();
        /// <summary>The technical levers the runtime interface offers (<see cref="SimuLean.Optimization.LeverRecord"/>):
        /// <c>path: label="…" unit=… min=… max=… step=… options=a|b group=… load=true</c>, where <c>path</c> is a factor path
        /// of a study (<c>Box 1.capacity</c>, <c>team:Ops.members</c>, <c>data:Arrivals.from</c>, <c>data:Arrivals</c>).
        /// Its base is the model's own value. Experiment metadata: no run reads them, and they are not checked at build
        /// (<see cref="SimuLean.Optimization.ExperimentCheck"/>).</summary>
        public List<string> Levers { get; set; } = new List<string>();
        /// <summary>The named scenarios the runtime interface offers and compares (<see cref="ScenarioConfig"/>). Experiment
        /// metadata: no run reads them.</summary>
        public List<ScenarioConfig> Scenarios { get; set; } = new List<ScenarioConfig>();
        /// <summary>The replications a comparison of the scenarios starts with (0 = <see cref="ScenarioConfig.DefaultReplications"/>).</summary>
        public int ExperimentReplications { get; set; }
        /// <summary>End condition: the run ends when the element <see cref="StopAt"/> has counted this many items (0 = off).</summary>
        public int StopAtCount { get; set; }
        /// <summary>End condition: the run stops when nothing is left to do — no event can move items and every
        /// item is out, at rest in a buffer without outputs, or surplus no element will ever take — or on a
        /// deadlock / stall.</summary>
        public bool StopWhenEmpty { get; set; }
        /// <summary>End condition: the run stops (<see cref="RunEndReason.NoProgress"/>) when no item has entered or left
        /// any element for this model time while items wait — a stall beside events that never run out (a periodic signal, a
        /// reaction), which the "when empty" check cannot see. 0 = off. Choose it longer than the longest process, stop or
        /// break of the model; an element off shift until its next window is never taken for a lack of progress.</summary>
        public double StopWhenNoProgressFor { get; set; }

        /// <summary>Downtime generators (timetable / MTBF-MTTR / shift / periodic) applied to elements.</summary>
        public List<DowntimeConfig> Downtimes { get; set; } = new List<DowntimeConfig>();

        /// <summary>Reactions: "when an element signals, if a condition, do actions" (<see cref="ReactionConfig"/>).</summary>
        public List<ReactionConfig> Reactions { get; set; } = new List<ReactionConfig>();

        /// <summary>The model's transport network (nodes and tracks), null = none. Elements are placed on its nodes
        /// (element parameter <c>location</c>) and spatial resource teams travel on it.</summary>
        public NetworkConfig Network { get; set; }

        /// <summary>Distance matrices between locations (teams with <c>Travel = "Matrix"</c> refer to one by id).</summary>
        public List<TravelMatrixConfig> TravelMatrices { get; set; } = new List<TravelMatrixConfig>();

        /// <summary>Walkable areas (teams with <c>Travel = "Grid"</c> refer to one by id).</summary>
        public List<WalkGridConfig> WalkGrids { get; set; } = new List<WalkGridConfig>();

        /// <summary>Resource teams: a dispatcher and its members. Elements use a team for
        /// their process and / or the transport of their items through their <c>processBy</c> / <c>transportBy</c> settings.</summary>
        public List<ResourceTeamConfig> ResourceTeams { get; set; } = new List<ResourceTeamConfig>();

        /// <summary>Lists. Elements reach them through <c>PushToList</c> (element → list id)
        /// and <c>PullFromList</c> (list id → element, parameter <c>query</c> = <see cref="Collections.ListQuerySpec"/> text)
        /// connections.</summary>
        public List<ListConfig> Lists { get; set; } = new List<ListConfig>();

        /// <summary>The model's named data tables: each with its source and the snapshot of it the
        /// run uses (<see cref="SimContext.Data"/>). A table without a snapshot is read when the model is built.</summary>
        public List<DataTableConfig> Tables { get; set; } = new List<DataTableConfig>();

        /// <summary>The project database (absolute path) that SQL tables read from; null / empty = none.</summary>
        public string DatabasePath { get; set; }

        /// <summary>What whoever made this model saw and the model itself does not show: a walk grid baked before its floor
        /// changed, roads that a map drew elsewhere. Every model built from it says them
        /// (<see cref="SimContext.ModelWarnings"/>), so a check, a run and its saved results do too. Not part of the model:
        /// <see cref="ModelComparison"/> leaves them out.</summary>
        [LeftOutWhenEmpty]
        public List<string> Warnings { get; set; } = new List<string>();

        /// <summary>The works that this model goes on with from their progress, and how they stood: its time 0 is
        /// that instant. Empty = the whole of the plan. For whoever reads its results; the build does not use it.</summary>
        [LeftOutWhenEmpty]
        public List<WorksStarted> StartedFrom { get; set; } = new List<WorksStarted>();

        /// <summary>Builds the calendar described by <see cref="StartDateTime"/>/<see cref="TimeUnitSeconds"/>.</summary>
        /// <summary>A deep copy (every list, dictionary and DTO; see <see cref="ConfigCloner"/>): change it freely, e.g. one
        /// per evaluation of an optimisation.</summary>
        public SimulationConfig Clone() => ConfigCloner.DeepClone(this);

        /// <summary>The model's calendar: its start date, time unit and holidays.</summary>
        public SimCalendar CreateCalendar()
            => string.IsNullOrWhiteSpace(StartDateTime)
                ? SimCalendar.Undated(TimeUnitSeconds > 0 ? TimeUnitSeconds : 1.0)
                : SimCalendar.Parse(StartDateTime, TimeUnitSeconds > 0 ? TimeUnitSeconds : 1.0);

        /// <summary>An empty model.</summary>
        public SimulationConfig()
        {
        }
    }

    /// <summary>How some works stood when a run took them up (<see cref="SimulationConfig.StartedFrom"/>).</summary>
    [Serializable]
    public sealed class WorksStarted
    {
        /// <summary>The station whose tasks they are, by name.</summary>
        public string Station;
        /// <summary>The instant, in the time of the whole plan: what a run tells is counted from it.</summary>
        public double Now;
        /// <summary>The same as a date (null = the model has none).</summary>
        public string Date;
        public int Done, UnderWay, ToDo;
        /// <summary>The share of the works done, by the time that the model gives to each task.</summary>
        public double ShareDone;
        /// <summary>How long the tasks still to do take over what the model gives them, by trade, for those seen at work (1 = the same).</summary>
        public Dictionary<string, double> TimeOverPlan = new Dictionary<string, double>();
        /// <summary>How far from that pace each run may take the works as a whole (0 = not at all).</summary>
        public double Spread;
    }

    /// <summary>
    /// One element of the model: its type (handler), name and typed settings (<see cref="ElementSettings"/>, one
    /// class per type — <see cref="ElementSettings.For"/>). Settings are read and written by path (<see cref="Get{T}"/>,
    /// <see cref="Set"/>: <c>capacity</c>, <c>delayStrategy.constantValue</c>, <c>tasks[0].priority</c>); a path the type
    /// does not declare fails, naming the element, the path and the closest valid ones.
    /// </summary>
    [Serializable]
    public class ElementConfig : IConfigValues
    {
        private string type;

        /// <summary>Its unique id (connections refer to it).</summary>
        public string Id { get; set; }                    // unique id (connections refer to it)
        /// <summary>The handler type name (e.g. "Source", "Queue"); setting it gives the config settings of that
        /// type when it has none or they are of another type — the settings the new type also has are kept.</summary>
        public string Type
        {
            get => type;
            set
            {
                type = value;
                var t = ElementSettings.TypeFor(value);
                if (t == null || (Settings != null && Settings.GetType() == t)) return;
                var old = Settings;
                Settings = ElementSettings.For(value);
                // the settings given (not the old type's defaults: a Queue's capacity 100 is not a Multi-Server's)
                if (old != null)
                    foreach (var (path, v) in new List<(string, object)>(SettingsPaths.Values(old, all: false)))
                        if (SettingsPaths.Declares(t, path)) SettingsPaths.SetValue(Settings, path, v, $"Element '{Name ?? Id}' ({value})");
            }
        }
        /// <summary>Its name (what results, studies and expressions call it).</summary>
        public string Name { get; set; }                  // element name
        /// <summary>The element's settings (null for a type the engine does not know).</summary>
        public ElementSettings Settings { get; set; }

        /// <summary>An empty element config.</summary>
        public ElementConfig()
        {
        }

        /// <summary>An element of an engine type (its settings start at their defaults).</summary>
        public ElementConfig(string id, string type, string name)
        {
            Id = id;
            Type = type;
            Name = name;
        }

        /// <summary>The settings as their type (null when they are of another one).</summary>
        public T SettingsAs<T>() where T : ElementSettings => Settings as T;

        private string Owner => $"Element '{Name ?? Id}' ({Type})";

        /// <summary>
        /// The setting at <paramref name="path"/> as <typeparamref name="T"/>; not given (or a path the type does not have) =
        /// <paramref name="defaultValue"/>. A value of another primitive type is converted (invariant culture).
        /// </summary>
        public T Get<T>(string path, T defaultValue = default(T))
            => ConfigValues.Get(Settings, Settings?.GetType(), path, defaultValue, Owner);

        /// <summary>Writes a setting (converted to its type); a path the element's type does not have fails, naming it and
        /// the closest valid ones.</summary>
        public void Set(string path, object value)
        {
            if (Settings == null)
                throw new ArgumentException($"{Owner}: '{Type}' is not an element type of the engine (its settings are unknown).");
            SettingsPaths.SetValue(Settings, path, value, Owner);
        }

        /// <summary>True when the setting has a value (false for a path the type does not have).</summary>
        public bool Has(string path) => TryGet(path, out _);

        /// <summary>The setting's value as stored (false when not given or not declared).</summary>
        public bool TryGet(string path, out object value) => ConfigValues.TryGet(Settings, Settings?.GetType(), path, Owner, out value);

        /// <summary>Clears a setting (its default applies again); nothing for a path the type does not have.</summary>
        public void Remove(string path) => ConfigValues.Remove(Settings, Settings?.GetType(), path, Owner);

        /// <summary>Every setting given, as (path, value) (<see cref="SettingsPaths.Values"/>).</summary>
        public IEnumerable<(string path, object value)> Values() => SettingsPaths.Values(Settings);
    }

    /// <summary>
    /// One connection between two elements (or an element and a list). Typed, with the keys <c>port</c> and <c>query</c>.
    /// </summary>
    [Serializable]
    public class ConnectionConfig
    {
        /// <summary>The ids of its ends (an element or a list).</summary>
        public string SourceId { get; set; }
        /// <summary>See <see cref="SourceId"/>.</summary>
        public string TargetId { get; set; }
        /// <summary>"General", "StockInput", "ReturnsOutput", "PushToList", "PullFromList", "PortInput", "PortOutput" (an unknown
        /// one fails the build).</summary>
        public string ConnectionType { get; set; }
        /// <summary>PortInput / PortOutput, or a list pulled into a ported element: the element's named port.</summary>
        public string Port { get; set; }
        /// <summary>PullFromList into a Combiner: its input (0 = the main input, k = component input k − 1; absent = main).</summary>
        public int? Input { get; set; }
        /// <summary>PullFromList: the query of the entries pulled (<see cref="Collections.ListQuerySpec"/> text; empty = any,
        /// the list's order).</summary>
        public string Query { get; set; }

        /// <summary>An empty connection.</summary>
        public ConnectionConfig()
        {
        }

        /// <summary>A connection between two ends.</summary>
        public ConnectionConfig(string sourceId, string targetId, string connectionType = "General")
        {
            SourceId = sourceId;
            TargetId = targetId;
            ConnectionType = connectionType;
        }

        /// <summary>The type of a connection as the model reads it: no type (a hand-written or JSON config) and
        /// <c>"Simple"</c> (the former name) are <c>"General"</c>, any other is returned as given. The one place this is
        /// decided: the factory wires by it and the model descriptions list flow by it, so they agree (a check
        /// of <c>== "General"</c> missed a connection without a type). A static method, not a property, so the
        /// config's JSON is unchanged.</summary>
        public static string EffectiveType(ConnectionConfig connection) => EffectiveType(connection?.ConnectionType);

        /// <summary>See <see cref="EffectiveType(ConnectionConfig)"/>.</summary>
        public static string EffectiveType(string connectionType) =>
            connectionType == null || connectionType == "Simple" ? "General" : connectionType;
    }

    /// <summary>A list: its name and default order (empty = FIFO).</summary>
    [Serializable]
    public class ListConfig
    {
        /// <summary>Its id (unique among its kind; what the model refers to).</summary>
        public string Id { get; set; }
        /// <summary>Its name.</summary>
        public string Name { get; set; }
        /// <summary>The default order of its entries (a field, empty = FIFO).</summary>
        public string DefaultOrderBy { get; set; } = "";
        /// <summary>The default order is descending.</summary>
        public bool DefaultDescending { get; set; }
        /// <summary>Fields defined on the list (labels, built-ins, formulas; monitored ones record statistics).</summary>
        public List<SimuLean.Collections.ListFieldSpec> Fields { get; set; } = new List<SimuLean.Collections.ListFieldSpec>();
    }

    /// <summary>Where a data table's rows come from.</summary>
    public enum DataSourceKind
    {
        /// <summary>Rows typed into the model (the snapshot is the data).</summary>
        Inline,
        /// <summary>A file: CSV / <c>.data</c> (read by the engine) or Excel (read in Unity).</summary>
        File,
        /// <summary>A SELECT on the project database (<see cref="SimulationConfig.DatabasePath"/>).</summary>
        Sql,
    }

    /// <summary>
    /// A named scenario of the model (<see cref="SimulationConfig.Scenarios"/>): what the runtime interface shows and what
    /// a comparison runs. Its values are factor levels of a study, <c>path=value</c> (<c>Box 1.capacity=3</c>,
    /// <c>team:Doctors.members[roster=Day]=5</c>, <c>data:Arrivals.from=Arrivals_Winter</c>); a path it does not set keeps
    /// the model's value.
    /// </summary>
    [Serializable]
    public class ScenarioConfig
    {
        /// <summary>Replications of a comparison when the model gives none.</summary>
        public const int DefaultReplications = 10;
        /// <summary>The longest description shown on one line.</summary>
        public const int MaxDescription = 140;

        /// <summary>Its id: letters, digits, '_' and '-', unique in the model; the scenario's name in the results.</summary>
        public string Name { get; set; }
        /// <summary>What the interface shows ("Winter peak").</summary>
        public string Title { get; set; }
        /// <summary>One line on what it changes.</summary>
        public string Description { get; set; }
        /// <summary>The scenario the others are compared with (at most one; none = the model as built).</summary>
        public bool Base { get; set; }
        /// <summary>Its values, <c>path=value</c> each (<see cref="SplitValue"/>).</summary>
        public List<string> Values { get; set; } = new List<string>();

        /// <summary>
        /// A value as (path, value), split at the first '=' outside brackets — a path may hold '=' inside a member
        /// selector (<c>team:Doctors.members[roster=Day]=5</c>); quotes inside brackets are skipped. Both sides trimmed; an
        /// unbalanced bracket or an empty side fails, naming the value.
        /// </summary>
        public static (string path, string value) SplitValue(string text)
        {
            string t = (text ?? "").Trim();
            int depth = 0, split = -1;
            bool quoted = false;
            char quote = '"';
            for (int i = 0; i < t.Length && split < 0; i++)
            {
                char c = t[i];
                if (quoted) { if (c == quote) quoted = false; continue; }
                if (depth > 0 && (c == '\'' || c == '"')) { quote = c; quoted = true; continue; }
                if (c == '[') depth++;
                else if (c == ']')
                {
                    if (--depth < 0) throw new FormatException($"Scenario value '{t}': a ']' without its '['.");
                }
                else if (c == '=' && depth == 0) split = i;
            }
            if (split < 0)
                throw new FormatException(depth > 0 || quoted ? $"Scenario value '{t}': a '[' is not closed."
                                                                        : $"Scenario value '{t}': write path=value (Box 1.capacity=3).");
            string path = t.Substring(0, split).Trim(), value = t.Substring(split + 1).Trim();
            if (path.Length == 0) throw new FormatException($"Scenario value '{t}': the path before '=' is empty.");
            if (value.Length == 0) throw new FormatException($"Scenario value '{t}': the value after '=' is empty.");
            return (path, value);
        }
    }

    /// <summary>
    /// A named data table: its source and the snapshot the run uses. The Unity layer takes the
    /// snapshot when it extracts the scene (every run start); a config written in code may leave <see cref="Columns"/>
    /// null and the factory reads the source when it builds the model (CSV / <c>.data</c> / SQL). Never read during a run.
    /// </summary>
    [Serializable]
    public class DataTableConfig
    {
        /// <summary>Its name.</summary>
        public string Name { get; set; }
        /// <summary>Where its rows come from (<see cref="DataSourceKind"/>).</summary>
        public DataSourceKind Source { get; set; } = DataSourceKind.Inline;
        /// <summary>File source: the path (absolute, or relative to the working directory / project).</summary>
        public string File { get; set; }
        /// <summary>File source: the Excel sheet (empty = the first).</summary>
        public string Sheet { get; set; }
        /// <summary>SQL source: the SELECT.</summary>
        public string Sql { get; set; }
        /// <summary>The snapshot (column → cells); null = not read yet.</summary>
        public Dictionary<string, List<string>> Columns { get; set; }
    }

    /// <summary>How a resource team's members move between places (<see cref="ResourceTeamConfig.Travel"/>).</summary>
    public enum TravelKind
    {
        /// <summary>No position: travel takes no time (the default).</summary>
        Abstract,
        /// <summary>On the model's network at the team's speed (traffic control optional).</summary>
        Network,
        /// <summary>By the distance matrix <see cref="ResourceTeamConfig.Matrix"/> at the team's speed.</summary>
        Matrix,
        /// <summary>In straight lines between the coordinates of the network's nodes (no obstacles, no tracks; a scene team's
        /// default).</summary>
        Straight,
        /// <summary>Free movement around obstacles on the walk grid <see cref="ResourceTeamConfig.WalkGrid"/> (A*).</summary>
        Grid,
        /// <summary>Kinematic, by axes between the coordinates of the network's nodes (<see cref="ResourceTeamConfig.AxisSpeed"/>,
        /// <see cref="ResourceTeamConfig.AxisAccel"/>).</summary>
        Axes,
        /// <summary>Times calibrated from Unity physics on the estimate model <see cref="ResourceTeamConfig.CalibrationBase"/>.</summary>
        Calibrated,
        /// <summary>Moves timed outside the engine (Unity physics in a scene run); distances from the estimate model.</summary>
        External,
    }

    /// <summary>
    /// A resource team (typed settings): its members and the dispatcher's orders; elements refer to it by
    /// <see cref="Id"/>. Every field is a setting read and written by its path (<c>speed</c>, <c>axisSpeed</c>,
    /// <c>members[0].loadTime</c>, <c>calibrationPairs[1].mean</c>) — the catalog's and a study's <c>team:T.key</c>; an
    /// undeclared path or an unknown option fails when written. The catalog adds <c>members</c> (the count) and
    /// <c>loadTime</c> / <c>unloadTime</c> (every member's).
    /// </summary>
    [Serializable]
    public sealed class ResourceTeamConfig : SettingsGroup, IConfigValues
    {
        /// <summary>The id the elements' uses refer to, and the team's name (empty = the id).</summary>
        [Setting(Role = R.Structural)] public string Id;
        /// <summary>Its name (unique in its list).</summary>
        [Setting(Role = R.Structural)] public string Name;
        /// <summary>The members (<c>members[i]</c>).</summary>
        public List<ResourceMemberConfig> Members = new List<ResourceMemberConfig>();
        /// <summary>Order of the requests: the name of one of <see cref="NamedOrders"/> (a choice for a study), or a
        /// <see cref="Collections.ListQuerySpec"/> text written in place (order part used: fields of the request or formulas over them, <c>|priority * 10 + age desc</c>; "" = first come, first served), or
        /// <c>rule:Type</c> — a dispatch rule (<see cref="SimuLean.Rules.IDispatchRule"/>; also as a named order's query).</summary>
        [Setting(Role = R.ChoiceFrom, OptionsFrom = "namedOrders", Logic = L.Dispatch, Form = F.Query, Context = "requestOrder", LogicDefault = "first come, first served")] public string RequestOrder = "";
        /// <summary>Named orders (<c>namedOrders[i]</c>: name, query) that <see cref="RequestOrder"/> or
        /// <see cref="ResourceOrder"/> may name; a named order's query reads the fields of what it orders.</summary>
        [Setting(Logic = L.Dispatch)] public List<NamedOrderSettings> NamedOrders;
        /// <summary>The parameters of its dispatch rule (a request order <c>rule:Type</c>) and of its
        /// <see cref="AssignmentRule"/> (<c>rule[i]</c> records, catalog <c>team:T.rule.&lt;Field&gt;</c>).</summary>
        [Setting(Role = R.Properties, Logic = L.None)] public List<PropertySettings> Rule;
        /// <summary>The rules this team used before a study set another, or none: their parameters in <see cref="Rule"/> are
        /// passed over by those it uses now. A study says it here by itself; absent = every parameter is of its own rules, and
        /// one they do not have is an error.</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public List<string> RuleParametersOf;
        /// <summary>Order of the free members: the name of one of <see cref="NamedOrders"/> (a choice for a study: nearest
        /// vs longest idle), or a <see cref="Collections.ListQuerySpec"/> text over the members written in place
        /// (<c>|distance</c>; "" = longest idle first).</summary>
        [Setting(Role = R.ChoiceFrom, OptionsFrom = "namedOrders", Logic = L.Dispatch, Form = F.Query, LogicDefault = "longest idle first")] public string ResourceOrder = "";
        /// <summary>Who chooses (<see cref="SimuLean.Resources.AssignmentMode"/>): TaskFirst (the default: each request, in request
        /// order, its best free member), ResourceFirst (each free member, in member order, its best request — the request field
        /// <c>distance</c> is measured from it) or Batch (the free members and the waiting single-member requests matched at once,
        /// least total distance or best total <see cref="AssignmentRule"/> score).</summary>
        [Setting("Assignment", Logic = L.Dispatch, LogicDefault = "task first")] public SimuLean.Resources.AssignmentMode Assignment = SimuLean.Resources.AssignmentMode.TaskFirst;
        /// <summary>Batch: the single-member requests are matched at every multiple of this period (0 = at every dispatch).</summary>
        [Setting("Batch period", Min = 0, Units = "time", Logic = L.Dispatch, LogicWhen = "assignment=Batch")] public double BatchPeriod;
        /// <summary>Batch: a choice rule scoring each pair of a request and a free member (<see cref="SimuLean.Rules.IAssignmentRule"/>;
        /// its parameters in <see cref="Rule"/>); empty = the member's distance to the request.</summary>
        [Setting(Role = R.Rule, RuleKind = "assignment", Logic = L.Dispatch, Form = F.Rule, LogicWhen = "assignment=Batch")] public string AssignmentRule = "";
        /// <summary>Batch: a planner decides the batch in place of the assignment — the name of a class
        /// (<see cref="SimuLean.Planning.IFleetPlanner"/>) or of a program registered on the machine that runs the model
        /// (<see cref="SimuLean.Planning.PlannerRegistry"/>); empty = none. Not with an <see cref="AssignmentRule"/>.</summary>
        [Setting("Planner", Role = R.MachineName, Logic = L.Dispatch, LogicWhen = "assignment=Batch")] public string Planner = "";
        /// <summary>The planner's parameters (<c>plannerParameters[i]</c> records, catalog <c>team:T.plannerParameters.&lt;name&gt;</c>);
        /// one not given keeps the planner's own value.</summary>
        [Setting(Role = R.Properties, Logic = L.None)] public List<PropertySettings> PlannerParameters;
        /// <summary>The planner <see cref="PlannerParameters"/> are for, when <see cref="Planner"/> is another: this one takes
        /// those it has, and the others are passed over. A study that varies the planner says it here by itself; a scene, the planner
        /// that a team names and its <see cref="Assignment"/> does not use. Empty = they are the planner's own, and one it does not
        /// have is an error.</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public string PlannerParametersOf = "";
        /// <summary>With a planner: a task it leaves out for longer than this is given by the team's own batch, ahead of the plan
        /// (above 0: a planner may leave a task out, and nothing may wait for ever).</summary>
        [Setting("Longest wait", Min = 0, Units = "time", Logic = L.None)] public double LongestWait;
        /// <summary>With a planner: the simulated time between a question and its plan taking effect (0 = at once). The plan before
        /// is followed meanwhile, and what its members start by then is not the new plan's to change.</summary>
        [Setting("Plan latency", Min = 0, Units = "time", Logic = L.None)] public double PlanLatency;
        /// <summary>With a planner that looks ahead: how wrong the times announced to it are, as the standard deviation of a
        /// factor of mean 1 on the time to go, drawn once for each work (0 = the expected times; 0.3 = off by about 30 %).</summary>
        [Setting("Announcement error", Min = 0, Logic = L.None)] public double AnnouncementError;
        /// <summary>How much each member carries, in the unit of the loads' <c>transportBy.loadSize</c> (boxes, kilos); 0 = not said: one
        /// load per trip.</summary>
        [Setting("Capacity", Min = 0, Logic = L.Resources, LogicWhen = "capacity!=|0")] public double Capacity;
        /// <summary>With a capacity and no planner: which loads a member takes together
        /// (<see cref="SimuLean.Resources.RoundRule"/>): None (one per trip), SamePickUp (others that wait at the same place, in
        /// request order, while they fit) or AnyPickUp (it goes on to other pick-ups until it is full or nothing waits). They
        /// are put down in the <see cref="DropOrder"/>.</summary>
        [Setting("Rounds", Logic = L.Dispatch, LogicWhen = "capacity!=|0")] public SimuLean.Resources.RoundRule Rounds = SimuLean.Resources.RoundRule.None;
        /// <summary>Rounds: how long a member that is not full waits at its last pick-up for more loads, once in a round (0 = it
        /// leaves with what there is).</summary>
        [Setting("Fill wait", Min = 0, Units = "time", Logic = L.Dispatch, LogicWhen = "capacity!=|0;rounds!=None")] public double FillWait;
        /// <summary>Rounds: the member waits up to <see cref="FillWait"/> at each place it picks up at, while it has room, and not once at the last;
        /// then it goes to the place of the first request in the team's order.</summary>
        [Setting("Wait at each pick-up", Logic = L.Dispatch, LogicWhen = "capacity!=|0;rounds=AnyPickUp;fillWait!=|0")] public bool WaitAtEachPickUp;
        /// <summary>Rounds: in which order the loads are put down (<see cref="SimuLean.Resources.DropOrder"/>): Nearest, AsLoaded or
        /// LastLoadedFirst.</summary>
        [Setting("Drop order", Logic = L.Dispatch, LogicWhen = "capacity!=|0;rounds!=None", LogicDefault = "the nearest first")] public SimuLean.Resources.DropOrder DropOrder = SimuLean.Resources.DropOrder.Nearest;
        /// <summary>Rounds: the most a round may be lengthened, in all, to collect more loads once it delivers, wherever they wait: at
        /// every stop it looks again (distance, metres on a network; 0 = only what is on its way; -1 = it collects nothing then).</summary>
        [Setting("Max detour", Min = -1, Units = "distance", Logic = L.Dispatch, LogicWhen = "capacity!=|0;rounds!=None")] public double MaxDetour = -1;
        /// <summary>Rounds: only loads for the same place in a round (a lift that serves one level per trip).</summary>
        [Setting("One drop per round", Logic = L.Dispatch, LogicWhen = "capacity!=|0;rounds!=None")] public bool OneDrop;
        /// <summary>How the members move (<see cref="TravelKind"/>); spatial members start at <see cref="HomeNode"/>. Its
        /// design, not a parameter.</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public TravelKind Travel = TravelKind.Abstract;
        /// <summary>Units of the team's speeds and times (<see cref="ResourceUnits"/>): Model = distance per time unit, time
        /// units; Physical = distance per second, seconds — converted at build with the calendar's seconds per time unit.</summary>
        [Setting(Logic = L.None)] public ResourceUnits Units = ResourceUnits.Model;
        /// <summary>The members' speed (Network, Matrix, Straight, Grid; the estimate of Calibrated / External).</summary>
        [Setting("Speed", Min = 0)] public double Speed = 1;
        /// <summary>Where spatial members start (a location of the model).</summary>
        [Setting(Role = R.Structural)] public string HomeNode;
        /// <summary>Spatial members walk back to <see cref="HomeNode"/> after each task and are free only there (default off:
        /// a free member waits where its last task ended).</summary>
        [Setting("Return home after each task")] public bool ReturnHome;
        /// <summary>Spatial teams: parking nodes the members share, one member each (<see cref="SimuLean.Resources.ParkingPool"/>):
        /// members without a home of their own start on them in order, and with <see cref="ReturnHome"/> a member goes after
        /// each task to the nearest free one instead of its home — spread over the floor, not stacked on one node.</summary>
        [Setting(Role = R.Structural)] public List<string> ParkingNodes;
        /// <summary>Spatial teams with <see cref="ParkingNodes"/>: a free member drives to the nearest free parking node and
        /// stays available on the way — any request takes it there and then (default off; it replaces
        /// <see cref="ReturnHome"/>'s walk when both are on).</summary>
        [Setting("Park when idle", Logic = L.Resources)] public bool ParkWhenIdle;
        /// <summary>Spatial teams: a task already given to a member that must wait before it starts (a hold before its first
        /// travel) is waited for where it starts — the member travels there empty at once (default off: it waits where it
        /// is).</summary>
        [Setting("Approach before start", Logic = L.Resources)] public bool ApproachBeforeStart;
        /// <summary>The members' batteries and the team's charging policy (absent = no energy: no battery, no charging).</summary>
        public EnergySettings Energy;
        /// <summary>The members share one rail (absent = none): they never pass or come closer than its gap, each move waits
        /// for the stretch it sweeps (<see cref="SimuLean.Resources.RailZone"/>). Axes or Straight travel.</summary>
        public RailSettings Rail;
        /// <summary>After each task a member completes it is not free until it has been turned round (a bay or a bed cleaned,
        /// a vehicle readied): the turnaround's time, optionally with a crew of another team (absent = free at once;
        /// <see cref="SimuLean.Resources.MemberTurnaround"/>).</summary>
        public TurnaroundSettings Turnaround;
        /// <summary>What a station's job does when an Immediate stop (a breakdown, a shift) of a member interrupts it
        /// (<see cref="SimuLean.Resources.ResourceStopPolicy"/>: HandOver — the default — or WaitForSame). Only jobs
        /// whose use has a preemption mode take part.</summary>
        [Setting(Logic = L.Resources)] public SimuLean.Resources.ResourceStopPolicy JobOnMemberStop = SimuLean.Resources.ResourceStopPolicy.HandOver;
        /// <summary>The members' speed while they carry something (the travels with <see cref="Speed"/>); 0 = the same
        /// as <see cref="Speed"/>.</summary>
        [Setting("Speed when loaded", Min = 0)] public double SpeedLoaded;
        /// <summary>Network travel: the way a member takes — the shortest (the default) or the one that takes it the least time at
        /// the speed it has, not the same where tracks have speed limits.</summary>
        [Setting("Route by", Logic = L.Resources)] public SimuLean.Resources.RouteCriterion RouteBy = SimuLean.Resources.RouteCriterion.Distance;
        /// <summary>Network travel under traffic control (one vehicle per track — <see cref="NetworkConfig.SegmentCapacity"/>,
        /// or the track's own —, per node with <see cref="NetworkConfig.NodeCapacity"/>; waits at nodes, deadlocks
        /// resolved and counted).</summary>
        [Setting("Traffic control")] public bool Traffic;
        /// <summary>Traffic control: what the members do about deadlocks (<see cref="SimuLean.Resources.TrafficDeadlocks"/>:
        /// Resolve — the default: drive on, a deadlock is resolved when it forms — or Avoid: enter a node only when the
        /// traffic can still be scheduled to rest, else wait; needs reserved nodes).</summary>
        [Setting("Deadlocks", Logic = L.Resources)] public SimuLean.Resources.TrafficDeadlocks TrafficDeadlocks = SimuLean.Resources.TrafficDeadlocks.Resolve;
        /// <summary>Traffic control: the time a member takes to turn 90° on the spot at a node where its heading changes (in
        /// proportion for other angles); 0 = turning takes no time.</summary>
        [Setting("Turn time per 90°", Min = 0)] public double TurnTime;
        /// <summary>Traffic control: the members drive either end first (a container AGV with all-wheel steer): a turn takes
        /// the smaller angle of the track to either end, so a member backs out of a dead end without turning round. Off (the
        /// default): the front leads, a reversal is a 180° turn.</summary>
        [Setting("Drives either end first")] public bool Bidirectional;
        /// <summary>Traffic control on reserved nodes: the length of a member's body behind its point, in the network's
        /// distance units (0, the default: a point). A member holds every node behind it within its length plus
        /// <see cref="VehicleGap"/> and gives each up as its tail clears it, so vehicles queue nose to tail. A member's own
        /// <see cref="ResourceMemberConfig.VehicleLength"/> goes first.</summary>
        [Setting("Vehicle length", Min = 0)] public double VehicleLength;
        /// <summary>Traffic control on reserved nodes: the clear distance a member keeps behind its tail to the next
        /// vehicle (0, the default).</summary>
        [Setting("Gap between vehicles", Min = 0)] public double VehicleGap;
        /// <summary>Traffic control: a member whose route meets a closed level crossing takes another way round it when there
        /// is one (at its next step, or at a branch before it), else waits and looks again when a crossing opens or closes
        /// (off by default). Counted as <c>reroutes</c>.</summary>
        [Setting("Re-route around closed crossings", Logic = L.Resources)] public bool RerouteAtCrossings;
        /// <summary>With <see cref="RerouteAtCrossings"/>: a member still waiting at a closed crossing after this time looks for
        /// another way again even if no crossing changed (0, the default: only when one changes).</summary>
        [Setting("Re-route retry time", Min = 0, Units = "time")] public double RerouteRetry;
        /// <summary>Spatial teams: a member carrying to or fetching from an element that rides on another member (a crane's
        /// platform) goes to the element's place when it sets off for it, and under traffic control re-plans on its way to
        /// the new place when the ridden member moves (off by default: the place of when the move was given, then on from
        /// there). Counted as <c>retargets</c>.</summary>
        [Setting("Follow riding elements", Logic = L.Resources)] public bool FollowRiders;
        /// <summary>Matrix travel: id of a <see cref="SimulationConfig.TravelMatrices"/> entry.</summary>
        [Setting(Role = R.Structural)] public string Matrix;
        /// <summary>Grid travel: id of a <see cref="SimulationConfig.WalkGrids"/> entry.</summary>
        [Setting(Role = R.Structural)] public string WalkGrid;
        /// <summary>Axes travel: max speed per axis x, y, z (0 = the axis does not move).</summary>
        [Setting("Axis speeds", Min = 0)] public double[] AxisSpeed = { 1, 1, 1 };
        /// <summary>Axes travel: acceleration per axis x, y, z (0 = instant).</summary>
        [Setting("Axis accelerations", Min = 0)] public double[] AxisAccel = { 0, 0, 0 };
        /// <summary>Axes travel: axes move one after the other (true) or together (false, default).</summary>
        [Setting("Axes one after the other")] public bool AxesSequential;
        /// <summary>Calibrated / External travel: the estimate model giving the distances (Network, Matrix or Grid, with this
        /// team's fields).</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public TravelKind? CalibrationBase;
        /// <summary>Calibrated travel: the fitted general model A, B, C (time = A + B · distance + C · loaded). Measured, not
        /// a parameter.</summary>
        [Setting(Role = R.Structural)] public double[] CalibrationFit = { 0, 0, 0 };
        /// <summary>Calibrated travel: the observed pairs (<c>calibrationPairs[i]</c>) and the samples a pair needs to be used.</summary>
        public List<CalibrationPairSettings> CalibrationPairs = new List<CalibrationPairSettings>();
        /// <summary>Calibration min samples; default 3.</summary>
        [Setting(Role = R.Structural)] public int CalibrationMinSamples = 3;

        private string Owner => "Resource team '" + (Name ?? Id) + "'";

        /// <summary>The setting at <paramref name="path"/> as <typeparamref name="T"/> (absent / not declared = the default).</summary>
        public T Get<T>(string path, T defaultValue = default(T))
            => ConfigValues.Get(this, typeof(ResourceTeamConfig), path, defaultValue, Owner);

        /// <summary>Writes a setting (converted to its type); an undeclared path fails naming the closest ones.</summary>
        public void Set(string path, object value) => SettingsPaths.SetValue(this, path, value, Owner);

        /// <summary>True when the setting has a value.</summary>
        public bool Has(string path) => TryGet(path, out _);

        /// <summary>The setting's value as stored (false when absent or not declared).</summary>
        public bool TryGet(string path, out object value) => ConfigValues.TryGet(this, typeof(ResourceTeamConfig), path, Owner, out value);

        /// <summary>Clears a setting (its default applies again).</summary>
        public void Remove(string path) => ConfigValues.Remove(this, typeof(ResourceTeamConfig), path, Owner);

        /// <summary>Every setting, as (path, value).</summary>
        public IEnumerable<(string path, object value)> Values() => SettingsPaths.Values(this);
    }

    /// <summary>A team's turnaround (<c>turnaround.*</c>): after each task a member completes it is busy for
    /// <see cref="Time"/> (SETUP) before it is free again, with a crew of another team when <see cref="Team"/> or
    /// <see cref="Requirements"/> name one (the member waits for it in WAITING_FOR_RESOURCE).</summary>
    [Serializable]
    public sealed class TurnaroundSettings : SettingsGroup
    {
        /// <summary>The turnaround's time, drawn for each turnaround from the member's own stream (absent = none).</summary>
        [Setting("Turnaround time", Logic = L.Resources)] public SamplerSettings Time;
        /// <summary>The crew's team (by id or name; empty = no crew, unless a requirement names its team). Not the team itself.</summary>
        [Setting(Role = R.Structural, Logic = L.Resources)] public string Team;
        /// <summary>The kinds of crew members needed, all at once (records; absent = one member of the team).</summary>
        [Setting(Logic = L.Resources)] public List<RequirementSettings> Requirements;
        /// <summary>The priority of the crew's requests: an expression over the member (empty = 1).</summary>
        [Setting(Role = R.Expression, Logic = L.Resources, Context = "priority", LogicDefaultValue = "1")] public string Priority;
    }

    /// <summary>A member of a resource team (<c>members[i]</c>).</summary>
    [Serializable]
    public sealed class ResourceMemberConfig : SettingsGroup
    {
        /// <summary>Its name (empty = the team's name and its number).</summary>
        [Setting(Role = R.Structural)] public string Name;
        /// <summary>The member's properties as <c>name = expression</c> records (skills, attributes): what requirement queries
        /// read.</summary>
        [Setting(Role = R.Structural)] public List<string> Properties = new List<string>();
        /// <summary>Its load and unload times (the catalog's <c>loadTime</c> / <c>unloadTime</c> set every member's).</summary>
        [Setting(Role = R.Structural)] public double LoadTime;
        /// <summary>See <see cref="LoadTime"/>.</summary>
        [Setting(Role = R.Structural)] public double UnloadTime;
        /// <summary>Spatial teams: the node it starts at and goes back to (<see cref="ResourceTeamConfig.ReturnHome"/>);
        /// empty = the team's next free parking node, else the team's <see cref="ResourceTeamConfig.HomeNode"/>.</summary>
        [Setting(Role = R.Structural)] public string HomeNode;
        /// <summary>A rail team (<see cref="ResourceTeamConfig.Rail"/>): the stretch of rail it serves, from / to along the rail's
        /// axis (<c>zoneTo</c> not above <c>zoneFrom</c> = the whole rail); with <c>rail.assignByZone</c> it gets only the work
        /// whose pick-up (and known drop) lies there.</summary>
        [Setting(Role = R.Structural)] public double ZoneFrom, ZoneTo;
        /// <summary>Traffic control: its own body length (0 = the team's <see cref="ResourceTeamConfig.VehicleLength"/>).</summary>
        [Setting(Role = R.Structural)] public double VehicleLength;
        /// <summary>A rail team with level crossings: its own legs, pairs (from, to) of offsets along the rail's axis from its
        /// position (empty = the team's <see cref="RailSettings.Legs"/>).</summary>
        [Setting(Role = R.Structural)] public double[] Legs;
    }

    /// <summary>A team's rail (<c>rail.*</c>): its members stand along one axis in a fixed order, never pass and keep
    /// <see cref="Gap"/> apart; a move waits (ZONE_WAIT) for the stretch it sweeps, a free neighbour in the way drives aside
    /// (<see cref="SimuLean.Resources.RailZone"/>).</summary>
    [Serializable]
    public sealed class RailSettings : SettingsGroup
    {
        /// <summary>The axis of the model the rail runs along (X, Y or Z): its design.</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public SimuLean.Resources.RailAxis Axis = SimuLean.Resources.RailAxis.X;
        /// <summary>The smallest distance between two neighbours' positions (their bodies and the safety distance), in model
        /// distance units.</summary>
        [Setting("Rail safety gap", Min = 0)] public double Gap;
        /// <summary>The rail's ends along its axis (<c>to</c> not above <c>from</c> = open ends).</summary>
        [Setting(Role = R.Structural)] public double From, To;
        /// <summary>A member gets only the work whose pick-up (and known drop) lies in its zone (<c>members[i].zoneFrom</c> /
        /// <c>zoneTo</c>; default on).</summary>
        [Setting("Members serve their zone", Logic = L.Resources)] public bool AssignByZone = true;
        /// <summary>At the run's start each member stands at a point drawn uniformly in its zone (within the rail's ends,
        /// the members kept <see cref="Gap"/> apart in rail order) instead of at its home, from its own stream
        /// (<c>&lt;member&gt;/start</c>); off (the default) draws nothing.</summary>
        [Setting("Start spread over the zones")] public bool StartInZone;
        /// <summary>Level crossings: nodes of the network where a vehicle lane crosses this rail (their position along the
        /// axis is the node's). A member's leg over one closes it to the vehicles (<see cref="SimuLean.Resources.LevelCrossing"/>);
        /// a move that would bring a leg over one a vehicle holds waits (CROSSING_WAIT).</summary>
        [Setting(Role = R.Structural)] public List<string> Crossings;
        /// <summary>The members' legs: pairs (from, to) of offsets along the axis from a member's position, in model distance
        /// units (a quay crane's land legs: −9, −7, 7, 9; widen them by half a vehicle's width). Empty: no legs.</summary>
        [Setting(Role = R.Structural)] public double[] Legs;
        /// <summary>Lanes: the name of a member property (<c>members[i].properties</c>, e.g. <c>level</c>) whose value is the
        /// member's lane. Members with different values run on separate tracks of this rail's geometry (one shuttle per level
        /// of an aisle) and never block, wait for or push each other; those with the same value keep their order and the
        /// gap. Every member needs the property. It does not route work: requests of a lane go to its members by a requirement
        /// on the same property. Empty (the default): one track for all.</summary>
        [Setting(Role = R.Structural)] public string LaneKey;
    }

    /// <summary>A team's energy (<c>energy.*</c>): every member has a battery of <see cref="Capacity"/>, used by distance
    /// (empty / loaded) and by time (idle / busy), charged at <see cref="Chargers"/> (<see cref="SimuLean.Resources.Battery"/>,
    /// <see cref="SimuLean.Resources.EnergyPolicy"/>). The thresholds are fractions of the capacity (0–1); the uses per hour
    /// and the charge rate are per hour of model time, converted with the calendar's seconds per time unit.</summary>
    [Serializable]
    public sealed class EnergySettings : SettingsGroup
    {
        /// <summary>A battery's capacity, in any energy unit (kWh, % …) the uses and the charge rate share.</summary>
        [Setting("Battery capacity", Min = 0)] public double Capacity = 100;
        /// <summary>The charge at the start of a run (a fraction of the capacity).</summary>
        [Setting("Initial charge", Min = 0, Max = 1)] public double Initial = 1;
        /// <summary>Energy per distance unit driven empty / with a load.</summary>
        [Setting("Use per distance, empty", Min = 0)] public double UsePerDistanceEmpty;
        /// <summary>See <see cref="UsePerDistanceEmpty"/>.</summary>
        [Setting("Use per distance, loaded", Min = 0)] public double UsePerDistanceLoaded;
        /// <summary>Energy per hour while not busy (idle, waiting, stopped) / while busy (working for a task).</summary>
        [Setting("Use per hour, idle", Min = 0)] public double UsePerHourIdle;
        /// <summary>See <see cref="UsePerHourIdle"/>.</summary>
        [Setting("Use per hour, busy", Min = 0)] public double UsePerHourBusy;
        /// <summary>Energy gained per hour at a charger.</summary>
        [Setting("Charge per hour", Min = 0)] public double ChargeRate = 100;
        /// <summary>A member under it at the end of a task drives to a charger and charges to <see cref="ChargeTo"/>, not
        /// available meanwhile.</summary>
        [Setting("Charge below", Min = 0, Max = 1, Logic = L.Resources)] public double ChargeBelow = 0.2;
        /// <summary>Where a charge ends.</summary>
        [Setting("Charge to", Min = 0, Max = 1, Logic = L.Resources)] public double ChargeTo = 0.9;
        /// <summary>A free member under it drives to a free charger and charges while staying available (0 = never).</summary>
        [Setting("Opportunity charge below", Min = 0, Max = 1, Logic = L.Resources)] public double OpportunityBelow;
        /// <summary>An opportunity charge gives way to any request once the charge reaches it (0 = from its start).</summary>
        [Setting("Opportunity charge yields above", Min = 0, Max = 1, Logic = L.Resources)] public double ReleaseAbove;
        /// <summary>The charger nodes, one member each (absent: a member charges where it stands, with no limit).</summary>
        [Setting(Role = R.Structural)] public List<string> Chargers;
    }

    /// <summary>The observed travel times of one pair of places of a calibrated team (<c>calibrationPairs[i]</c>; it was a
    /// record <c>from|to|loaded|mean|sd|n</c>).</summary>
    [Serializable]
    public sealed class CalibrationPairSettings : SettingsGroup
    {
        /// <summary>The places the moves went from and to.</summary>
        [Setting(Role = R.Structural)] public string From, To;
        /// <summary>Moves with a load (true) or empty.</summary>
        [Setting(Role = R.Structural)] public bool Loaded;
        /// <summary>The mean and standard deviation of the observed times.</summary>
        [Setting(Role = R.Structural)] public double Mean, Sd;
        /// <summary>How many moves were observed.</summary>
        [Setting(Role = R.Structural)] public int N;

        /// <summary>The engine's statistics of the pair.</summary>
        public SimuLean.Resources.CalibratedTravel.PairStat ToStat()
            => new SimuLean.Resources.CalibratedTravel.PairStat { From = From, To = To, Loaded = Loaded, Mean = Mean, Sd = Sd, N = N };

        /// <summary>The settings of the engine's statistics of a pair.</summary>
        public static CalibrationPairSettings Of(SimuLean.Resources.CalibratedTravel.PairStat p)
            => new CalibrationPairSettings { From = p.From, To = p.To, Loaded = p.Loaded, Mean = p.Mean, Sd = p.Sd, N = p.N };
    }

    /// <summary>A walkable area: a grid on the x / z plane from (<see cref="OriginX"/>, <see cref="OriginZ"/>), cells of
    /// <see cref="CellSize"/>, <see cref="Rows"/> (row = z index, char = x index; '#' blocked, '.' free).</summary>
    [Serializable]
    public class WalkGridConfig
    {
        /// <summary>Its id (unique among its kind; what the model refers to).</summary>
        public string Id { get; set; }
        /// <summary>The x of the grid's origin corner.</summary>
        public double OriginX { get; set; }
        /// <summary>The z of the grid's origin corner.</summary>
        public double OriginZ { get; set; }
        /// <summary>The height of the walkable floor.</summary>
        public double Y { get; set; }
        /// <summary>The side of a cell; default 0.5.</summary>
        public double CellSize { get; set; } = 0.5;
        /// <summary>The rows of cells (row = z index, char = x index; '#' blocked, '.' free).</summary>
        public List<string> Rows { get; set; } = new List<string>();
        /// <summary>The side of the cells its footfall is counted in (the grid's cells grouped to about this size);
        /// default 1.</summary>
        public double FootfallCellSize { get; set; } = 1.0;
    }

    /// <summary>A distance matrix: its entries (<see cref="TravelMatrixEntryConfig"/>); <see cref="Symmetric"/> = a missing
    /// pair uses the reverse one.</summary>
    [Serializable]
    public class TravelMatrixConfig
    {
        /// <summary>Its id (unique among its kind; what the model refers to).</summary>
        public string Id { get; set; }
        /// <summary>A missing pair uses the reverse one; default true.</summary>
        public bool Symmetric { get; set; } = true;
        /// <summary>The distances between pairs of locations.</summary>
        public List<TravelMatrixEntryConfig> Entries { get; set; } = new List<TravelMatrixEntryConfig>();
    }

    /// <summary>The distance between two locations of a travel matrix (it was a record <c>from|to|distance</c>).</summary>
    [Serializable]
    public sealed class TravelMatrixEntryConfig
    {
        /// <summary>The locations.</summary>
        public string From, To;
        /// <summary>The distance from <see cref="From"/> to <see cref="To"/>.</summary>
        public double Distance;

        /// <summary>An entry.</summary>
        public static TravelMatrixEntryConfig Of(string from, string to, double distance)
            => new TravelMatrixEntryConfig { From = from, To = to, Distance = distance };
    }

    /// <summary>A transport network: its nodes and tracks (typed records; they were texts <c>id|x|y|z</c> and
    /// <c>from|to|length|bidirectional|type</c>).</summary>
    [Serializable]
    public class NetworkConfig
    {
        /// <summary>The nodes of the network.</summary>
        public List<NetworkNodeConfig> Nodes { get; set; } = new List<NetworkNodeConfig>();
        /// <summary>The tracks between its nodes.</summary>
        public List<NetworkTrackConfig> Tracks { get; set; } = new List<NetworkTrackConfig>();
        /// <summary>Traffic: vehicles a track holds at once (teams with <c>Traffic</c>); a track's own
        /// <see cref="NetworkTrackConfig.Capacity"/> goes first.</summary>
        public int SegmentCapacity { get; set; } = 1;
        /// <summary>Traffic: vehicles that can stand on a node at once; 0 (the default) = nodes are not reserved — a
        /// vehicle only reserves tracks. With 1 or more a vehicle holds the node it stands on (idle, parked and working
        /// members too) and reserves the next track and its end node together. A node's own
        /// <see cref="NetworkNodeConfig.Capacity"/> goes first.</summary>
        public int NodeCapacity { get; set; }
        /// <summary>Traffic: how long a standing vehicle whose step has no end the traffic can see is waited for by the
        /// vehicles of avoiding teams (<see cref="SimuLean.Resources.TrafficControl.Patience"/>); 0 (the default) = for good.
        /// In the model's time units.</summary>
        public double TrafficPatience { get; set; }
        /// <summary>Traffic zones: groups of nodes holding at most a number of vehicles at once (<c>zones[i]</c>; the nodes are
        /// reserved). None by default.</summary>
        public List<NetworkZoneConfig> Zones { get; set; } = new List<NetworkZoneConfig>();
        /// <summary>Classes of tracks (<c>profiles[i]</c>): a kind of road, a slow zone. A track names one
        /// (<see cref="NetworkTrackConfig.Profile"/>). None by default.</summary>
        public List<NetworkProfileConfig> Profiles { get; set; } = new List<NetworkProfileConfig>();
    }

    /// <summary>A class of tracks of the network, with what its tracks share: a speed limit and how much of it is
    /// reached.</summary>
    [Serializable]
    public sealed class NetworkProfileConfig
    {
        /// <summary>Its id (unique; not a node's, a zone's or a track's name; no '.' or ':'): the factor paths are
        /// <c>network:&lt;id&gt;.maxSpeed</c> and <c>network:&lt;id&gt;.speedFactor</c>.</summary>
        public string Id;
        /// <summary>The highest speed on its tracks, in m/s whatever the model's time unit (0 = no limit); a track's own goes
        /// first.</summary>
        public double MaxSpeed;
        /// <summary>Multiplies the limit of its tracks, also a track's own (0.8 = a fifth slower).</summary>
        public double SpeedFactor = 1;

        /// <summary>A class of tracks.</summary>
        public static NetworkProfileConfig Of(string id, double maxSpeed) => new NetworkProfileConfig { Id = id, MaxSpeed = maxSpeed };
    }

    /// <summary>A traffic zone of the network: a group of nodes (a station's loop, a lane link) that holds at most
    /// <see cref="Capacity"/> vehicles at once. A vehicle enters only when there is room and holds the zone until its tail
    /// has left the last of its nodes; deadlock avoidance takes the zone as one resource.</summary>
    [Serializable]
    public sealed class NetworkZoneConfig
    {
        /// <summary>Its id (unique; not a node's or a track's name; no '.' or ':'): the factor path is
        /// <c>network:&lt;id&gt;.capacity</c>, its results <c>traffic.zone:&lt;id&gt;:&lt;statistic&gt;</c>.</summary>
        public string Id;
        /// <summary>Its nodes (ids of the network).</summary>
        public List<string> Nodes = new List<string>();
        /// <summary>Vehicles in it at once (1 or more).</summary>
        public int Capacity = 1;

        /// <summary>A zone.</summary>
        public static NetworkZoneConfig Of(string id, int capacity, params string[] nodes)
            => new NetworkZoneConfig { Id = id, Capacity = capacity, Nodes = new List<string>(nodes) };
    }

    /// <summary>A node of the transport network: its id and coordinates.</summary>
    [Serializable]
    public sealed class NetworkNodeConfig
    {
        /// <summary>The node's id (the location elements and teams name).</summary>
        public string Id;
        /// <summary>Its coordinates.</summary>
        public double X, Y, Z;
        /// <summary>Traffic: vehicles that can stand on it at once (0 = the network's <see cref="NetworkConfig.NodeCapacity"/>).</summary>
        public int Capacity;

        /// <summary>A node.</summary>
        public static NetworkNodeConfig Of(string id, double x, double y, double z) => new NetworkNodeConfig { Id = id, X = x, Y = y, Z = z };
    }

    /// <summary>A track between two nodes of the transport network.</summary>
    [Serializable]
    public sealed class NetworkTrackConfig
    {
        /// <summary>The nodes it joins.</summary>
        public string From, To;
        /// <summary>Its length (&lt; 0 = the straight distance between the nodes).</summary>
        public double Length = -1;
        /// <summary>Whether it is travelled both ways.</summary>
        public bool Bidirectional = true;
        /// <summary>What it is.</summary>
        public SimuLean.Transport.TrackType Type = SimuLean.Transport.TrackType.TravelPath;
        /// <summary>Traffic: vehicles it holds at once (0 = the network's <see cref="NetworkConfig.SegmentCapacity"/>).</summary>
        public int Capacity;
        /// <summary>Its class (the id of a <see cref="NetworkProfileConfig"/>; null = none).</summary>
        public string Profile;
        /// <summary>The highest speed of a vehicle on it, in m/s whatever the model's time unit (0 = its class's).</summary>
        public double MaxSpeed;

        /// <summary>A track.</summary>
        public static NetworkTrackConfig Of(string from, string to, double length, bool bidirectional, SimuLean.Transport.TrackType type)
            => new NetworkTrackConfig { From = from, To = to, Length = length, Bidirectional = bidirectional, Type = type };
    }

    /// <summary>
    /// A reaction (built by <see cref="ReactionBuilder"/>): its source elements (ids) and its typed settings
    /// (<see cref="ReactionSettings"/>), read and written by path — <c>reactionEnabled</c>, <c>signal</c>,
    /// <c>state</c>, <c>condition</c>, <c>period</c> / <c>firstTime</c> / <c>atTime</c> / <c>atTimes</c>, <c>timing</c> and the actions
    /// <c>actions[0].kind</c>, <c>actions[0].target</c>, <c>actions[0].value</c>…; an undeclared path or an unknown option fails
    /// when written.
    /// </summary>
    [Serializable]
    public class ReactionConfig : IConfigValues
    {
        /// <summary>Its id (unique among its kind; what the model refers to).</summary>
        public string Id { get; set; }
        /// <summary>The ids of the elements it listens to (none for a time signal).</summary>
        public List<string> Sources { get; set; } = new List<string>();
        /// <summary>Its typed settings.</summary>
        public ReactionSettings Settings { get; set; } = new ReactionSettings();

        /// <summary>An empty reaction.</summary>
        public ReactionConfig() { }
        /// <summary>A reaction listening to its source elements.</summary>
        public ReactionConfig(string id, params string[] sources) : this() { Id = id; Sources.AddRange(sources); }

        private string Owner => "Reaction '" + Id + "'";

        /// <summary>The setting at <paramref name="path"/> as <typeparamref name="T"/> (absent / not declared = the default).</summary>
        public T Get<T>(string path, T defaultValue = default(T))
            => ConfigValues.Get(Settings, typeof(ReactionSettings), path, defaultValue, Owner);

        /// <summary>Writes a setting (converted to its type); an undeclared path or an unknown option fails.</summary>
        public void Set(string path, object value)
        {
            if (Settings == null) Settings = new ReactionSettings();
            SettingsPaths.SetValue(Settings, path, value, Owner);
        }

        /// <summary>True when the setting has a value.</summary>
        public bool Has(string path) => TryGet(path, out _);

        /// <summary>The setting's value as stored (false when absent or not declared).</summary>
        public bool TryGet(string path, out object value) => ConfigValues.TryGet(Settings, typeof(ReactionSettings), path, Owner, out value);

        /// <summary>Clears a setting (its default applies again).</summary>
        public void Remove(string path) => ConfigValues.Remove(Settings, typeof(ReactionSettings), path, Owner);

        /// <summary>Every setting given, as (path, value).</summary>
        public IEnumerable<(string path, object value)> Values() => SettingsPaths.Values(Settings);

        /// <summary>Appends an action (an option by its name; a number value is kept as its text — the builder reads a plain
        /// number as a number, anything else as an expression) and returns its number (1 = first).</summary>
        public int AddAction(string kind, string target = null, string name = null, object value = null, string state = null,
                             string mode = null, double duration = 0, string team = null, int count = 0,
                             string group = null, string condition = null, string color = null, double scale = 0,
                             string model = null, bool keepScale = false, string modelMode = null,
                             string durationMode = null, string place = null, string via = null, string part = null,
                             string motion = null, double? amount = null, string axis = null, string ease = null,
                             bool returnAfter = false, bool withPrevious = false, string effect = null,
                             string message = null, string waitSignal = null, string until = null,
                             string fillLabel = null, double fillCapacity = 0)
        {
            if (Settings == null) Settings = new ReactionSettings();
            if (Settings.Actions == null) Settings.Actions = new List<ReactionActionSettings>();
            int k = Settings.Actions.Count;
            string at = "actions[" + k.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]";
            var a = new ReactionActionSettings
            {
                Kind = (SimuLean.Signals.ReactionActionKind)SettingsPaths.Convert(kind, typeof(SimuLean.Signals.ReactionActionKind), Owner, at + ".kind"),
                Target = target, Name = name, State = state,
                Value = value == null ? null : value is string text ? text
                      : Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture).ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                Duration = duration != 0 ? duration : (double?)null,
                Team = team, Count = team != null ? count : (int?)null,
                Group = string.IsNullOrWhiteSpace(group) ? null : group.Trim(),
                OnlyIf = string.IsNullOrWhiteSpace(condition) ? null : condition.Trim(),
                Color = string.IsNullOrWhiteSpace(color) ? null : color.Trim(),
                Scale = scale != 0 ? scale : (double?)null,
                Model = string.IsNullOrWhiteSpace(model) ? null : model.Trim(),
                KeepScale = keepScale ? true : (bool?)null,
                FillLabel = string.IsNullOrWhiteSpace(fillLabel) ? null : fillLabel.Trim(),
                FillCapacity = fillCapacity != 0 ? fillCapacity : (double?)null,
                Place = string.IsNullOrWhiteSpace(place) ? null : place.Trim(),
                Via = string.IsNullOrWhiteSpace(via) ? null : via.Trim(),
                Part = string.IsNullOrWhiteSpace(part) ? null : part.Trim(),
                Effect = string.IsNullOrWhiteSpace(effect) ? null : effect.Trim(),
                Message = string.IsNullOrWhiteSpace(message) ? null : message.Trim(),
                Until = string.IsNullOrWhiteSpace(until) ? null : until.Trim(),
                Amount = amount,
                ReturnAfter = returnAfter ? true : (bool?)null,
                WithPrevious = withPrevious ? true : (bool?)null,
            };
            if (mode != null) a.Mode = (StopMode)SettingsPaths.Convert(mode, typeof(StopMode), Owner, at + ".mode");
            if (waitSignal != null) a.WaitSignal = (SimuLean.Signals.SignalKind)SettingsPaths.Convert(waitSignal, typeof(SimuLean.Signals.SignalKind), Owner, at + ".waitSignal");
            if (modelMode != null) a.ModelMode = (ItemModelMode)SettingsPaths.Convert(modelMode, typeof(ItemModelMode), Owner, at + ".modelMode");
            if (durationMode != null) a.DurationMode = (SimuLean.Signals.VisualDuration)SettingsPaths.Convert(durationMode, typeof(SimuLean.Signals.VisualDuration), Owner, at + ".durationMode");
            if (motion != null) a.Motion = (SimuLean.Signals.VisualMotion)SettingsPaths.Convert(motion, typeof(SimuLean.Signals.VisualMotion), Owner, at + ".motion");
            if (axis != null) a.Axis = (SimuLean.Signals.VisualAxis)SettingsPaths.Convert(axis, typeof(SimuLean.Signals.VisualAxis), Owner, at + ".axis");
            if (ease != null) a.Ease = (SimuLean.Signals.VisualEase)SettingsPaths.Convert(ease, typeof(SimuLean.Signals.VisualEase), Owner, at + ".ease");
            Settings.Actions.Add(a);
            return k + 1;
        }
    }

    /// <summary>The settings of a reaction: when it fires (its signal, state filter, condition, the time
    /// signals' times), when its actions run and the actions, in order. What the reaction is (its signal, actions, modes) is
    /// its design, not a parameter (by decision): the catalog offers <c>reactionEnabled</c>, the time signals' times
    /// and the actions' plain numbers.</summary>
    [Serializable]
    public sealed class ReactionSettings : SettingsGroup
    {
        /// <summary>Whether it reacts at all (a study switches any reaction on / off).</summary>
        [Setting("Enabled")] public bool ReactionEnabled = true;
        /// <summary>What it listens to (an element's signal or a time signal).</summary>
        [Setting(Role = R.Structural, Logic = L.Reaction)] public SimuLean.Signals.SignalKind Signal = SimuLean.Signals.SignalKind.ItemEntered;
        /// <summary>A resource team whose every member it listens to as well (absent = none): their loads and unloads
        /// (<c>Loading</c> / <c>Unloading</c>), state changes and stops.</summary>
        [Setting(Role = R.Structural, Logic = L.Reaction)] public string SourceTeam;
        /// <summary>StateChanged: the state it reacts to (absent = any).</summary>
        [Setting(Role = R.Structural, Logic = L.Reaction)] public string State;
        /// <summary>Message: the message it listens to (its name); its sources / team say whom it listens for (none = every
        /// message of that name).</summary>
        [Setting(Role = R.Structural, Logic = L.Reaction)] public string Message;
        /// <summary>The condition that must hold for the actions to run (an expression; absent = always).</summary>
        [Setting(Role = R.Structural, Logic = L.Reaction)] public string Condition;
        /// <summary>A photo-eye signal (EyeBlocked / EyeCleared / EyeJammed): only the sensor so named on its lanes (absent = any).</summary>
        [Setting(Role = R.Structural, Logic = L.Reaction)] public string Sensor;
        /// <summary>Every: the period (required) and the first time (absent = one period after the start).</summary>
        [Setting("Every: period", Units = "time", Min = 0)] public double? Period;
        /// <summary>See <see cref="Period"/>.</summary>
        [Setting("Every: first time", Units = "time", Min = 0)] public double? FirstTime;
        /// <summary>AtTime: the time (required).</summary>
        [Setting("At time", Units = "time", Min = 0)] public double? AtTime;
        /// <summary>AtTimes: the times (required, each ≥ 0; e.g. the carrier cut-offs), fired in time order.</summary>
        [Setting("At times", Units = "time", Min = 0)] public double[] AtTimes;
        /// <summary>When the actions run (<see cref="SimuLean.Signals.SignalDelivery"/>).</summary>
        [Setting(Role = R.Structural, Logic = L.Reaction)] public SimuLean.Signals.SignalDelivery Timing = SimuLean.Signals.SignalDelivery.NextEvent;
        /// <summary>The actions, in order (<c>actions[i]</c>).</summary>
        [Setting(Logic = L.Reaction)] public List<ReactionActionSettings> Actions;
    }

    /// <summary>
    /// One action of a reaction (<c>actions[i]</c>; it was the keys <c>actions[N].field</c> of a parameter bag). One record for
    /// every kind: each kind reads the fields it needs (<see cref="ReactionBuilder"/>) and the others stay absent. A new kind
    /// is a value of <see cref="SimuLean.Signals.ReactionActionKind"/> with its case in the builder and the run; a field it
    /// needs that no kind has yet is one more field here.
    /// </summary>
    [Serializable]
    public sealed class ReactionActionSettings : SettingsGroup
    {
        /// <summary>What it does.</summary>
        [Setting(Role = R.Structural, Logic = L.Reaction)] public SimuLean.Signals.ReactionActionKind Kind;
        /// <summary>The element it acts on (absent = the signal's element).</summary>
        [Setting(Role = R.Structural)] public string Target;
        /// <summary>The label, property or list it writes.</summary>
        [Setting(Role = R.Structural)] public string Name;
        /// <summary>The value: a plain number (a catalog parameter) or an expression.</summary>
        [Setting("Action value", Role = R.Expression, Logic = L.Reaction)] public string Value;
        /// <summary>A condition of this action alone (an expression; absent = always).</summary>
        [Setting(Role = R.Structural, Logic = L.Reaction)] public string OnlyIf;
        /// <summary>Stop: the state, the mode and the duration (absent = until resumed).</summary>
        [Setting(Role = R.Structural)] public string State;
        /// <summary>See <see cref="State"/>.</summary>
        [Setting(Role = R.Structural, Logic = L.Reaction)] public StopMode Mode = StopMode.Immediate;
        /// <summary>See <see cref="State"/>. A visual action: its duration, read by <see cref="DurationMode"/> — never a study
        /// factor (the catalog leaves out a visual action's duration: it changes only what is drawn).</summary>
        [Setting("Action: duration (stop / wait timeout)", Units = "time", Min = 0)] public double? Duration;
        /// <summary>Set Fractions: the split's fractions, one per output (normalised).</summary>
        [Setting("Action: split fractions", Min = 0)] public double[] Fractions;
        /// <summary>Stop / resume members of a team: the team and how many (0 = all).</summary>
        [Setting(Role = R.Structural)] public string Team;
        /// <summary>See <see cref="Team"/>.</summary>
        [Setting("Action: members", Min = 0)] public int? Count;
        /// <summary>Stop / resume: the group of stops a resume ends.</summary>
        [Setting(Role = R.Structural)] public string Group;
        /// <summary>Send Message / Wait For Signal: the message's name.</summary>
        [Setting(Role = R.Structural, Logic = L.Reaction)] public string Message;
        /// <summary>Wait For Signal: the signal waited for (of the target element, or of the team's members; a Message of anyone).</summary>
        [Setting(Role = R.Structural, Logic = L.Reaction)] public SimuLean.Signals.SignalKind? WaitSignal;
        /// <summary>Wait For Signal: the condition the waited signal must meet (an expression: item / element = the waiting
        /// firing's, waited = the waited signal's item, signal = what it carries; absent = any).</summary>
        [Setting(Role = R.Structural, Logic = L.Reaction)] public string Until;
        /// <summary>Set Item Look: the colour given to the item's visual (<c>#RRGGBB</c>, <c>#RRGGBBAA</c>, <c>#RGB</c> or a name;
        /// absent = its own). View-only, so not a parameter.</summary>
        [Setting("Action: item colour", Role = R.Structural,
                 Description = "Set Item Look: the colour of the item's visual (#RRGGBB, #RRGGBBAA, #RGB or a name: red, green, blue…); absent = unchanged. View only.")]
        public string Color;
        /// <summary>Set Item Look: the scale of the item's visual, a factor of its own size (absent = unchanged). View-only:
        /// the item's size labels (lanes, packing) stay as they are.</summary>
        [Setting("Action: item scale", Role = R.Structural, Min = 0,
                 Description = "Set Item Look: the scale of the item's visual, a factor of its own size (absent = unchanged). View only: the item's size labels do not change.")]
        public double? Scale;
        // Set Item Look's variant is the action's Value: a text expression ('Primer', item.colour) naming the material its
        // view shows (a name the view does not know = the model's own material).
        /// <summary>Set Item Model: the 3D model the item's visual becomes, a library model / prefab by name (as
        /// <c>simulean_place_model</c> names it). View-only, so not a parameter.</summary>
        [Setting("Action: item model", Role = R.Structural,
                 Description = "Set Item Model: the 3D model the item's visual becomes, a library model by name (as simulean_place_model names it). View only.")]
        public string Model;
        /// <summary>Set Item Model: Replace swaps the item's model, AddInside shows the model inside the item (its scale is
        /// <see cref="Scale"/>; absent = fitted to the item's inside).</summary>
        [Setting(Role = R.Structural, Logic = L.Reaction,
                 Description = "Set Item Model: Replace swaps the item's 3D model; AddInside shows the model inside the item (scale = a factor; absent = fitted to its inside). View only.")]
        public ItemModelMode ModelMode = ItemModelMode.Replace;
        /// <summary>Set Item Model (Replace): the new visual keeps the former one's scale (absent / false = the model's own).</summary>
        [Setting("Action: keep the item's scale", Role = R.Structural,
                 Description = "Set Item Model, Replace: the new model keeps the scale of the item's former visual (false = the model's own). View only.")]
        public bool? KeepScale;
        /// <summary>Set Item Look: the label whose value is drawn as a fill inside the item (a container whose content is
        /// counted in labels), or a prefix ending in <c>*</c> whose numeric labels are added up (<c>stock_*</c>); absent = no fill.</summary>
        [Setting("Action: fill label", Role = R.Structural,
                 Description = "Set Item Look: draws a fill level inside the item from a label (or the sum of the labels with a prefix: stock_*) against fillCapacity, following the label as it changes; absent = no fill. View only.")]
        public string FillLabel;
        /// <summary>Set Item Look with <see cref="FillLabel"/>: the value drawn full (absent = the item's <c>capacity</c> label).</summary>
        [Setting("Action: fill capacity", Role = R.Structural, Min = 0,
                 Description = "Set Item Look with fillLabel: the value drawn full (absent = the item's capacity label). View only.")]
        public double? FillCapacity;

        // The visual actions (Move / Turn Item, Animate Part, Attach / Detach Item, Show / Hide Part, Effect) are view only,
        // so every field of theirs is structural: a design of the picture, never a study factor.

        /// <summary>A visual action: how <see cref="Duration"/> is read (Seconds, a Fraction of the stay known at the signal,
        /// a Speed, or the Rest).</summary>
        [Setting(Role = R.Structural, Logic = L.Reaction,
                 Description = "A visual action: how 'duration' is read: Seconds (model time), Fraction (0..1] of the stay known at the signal (signal.stay), Speed (m/s or degrees/s), Rest (until the next action's signal or the exit; no number). View only.")]
        public SimuLean.Signals.VisualDuration DurationMode = SimuLean.Signals.VisualDuration.Seconds;
        /// <summary>Move Item / Turn Item / Animate Part: the place, a socket or node of the element's model, <c>Exit</c>,
        /// <c>MySlot</c>, <c>Next.Take</c>, or an expression (<c>item.bay</c>); Animate Part also <c>Rest</c>.</summary>
        [Setting("Action: place", Role = R.Structural,
                 Description = "Move Item / Turn Item / Animate Part: the place, a socket or node of the element's model (Place_Occupant_Stand_0, Exit, MySlot = the item's slot, Next.Take) or an expression (item.bay, item.lane == 1 ? 'Slot_1' : 'Slot_2'); Animate Part also Rest (its rest pose). View only.")]
        public string Place;
        /// <summary>Move Item: the waypoints in order (<c>Path_*</c>, or names separated by <c>|</c>); absent = straight.</summary>
        [Setting("Action: via", Role = R.Structural,
                 Description = "Move Item: the waypoints in order, a node pattern (Path_*: by their number) or names separated by '|'; absent = straight. View only.")]
        public string Via;
        /// <summary>Animate / Attach / Detach / Show / Hide / Effect: the named node of the element's own model.</summary>
        [Setting("Action: part", Role = R.Structural,
                 Description = "Animate Part / Attach Item / Detach Item / Show Part / Hide Part / Effect: a named node of the element's own model (Table, Lift, Robot_1). View only.")]
        public string Part;
        /// <summary>Turn Item / Animate Part: how (Auto: from the fields given); Move Item: straight (Auto) or Square.</summary>
        [Setting(Role = R.Structural, Logic = L.Reaction,
                 Description = "Turn Item / Animate Part: Rotate (by amount, degrees), Translate (by amount, metres; with a place and no amount, along the axis until the item the part carries, else its origin, is level with the place), ToPlace, Flow (Turn Item: to the flow); Move Item: Square (across the element's flow onto the place's line, then along it; no via); Auto = from the fields given (Move Item: straight, or along its via). View only.")]
        public SimuLean.Signals.VisualMotion Motion = SimuLean.Signals.VisualMotion.Auto;
        /// <summary>Turn Item / Animate Part: degrees (rotate) or metres (translate).</summary>
        [Setting("Action: amount", Role = R.Structural,
                 Description = "Turn Item / Animate Part: degrees for a rotation (+/-), metres for a translation. View only.")]
        public double? Amount;
        /// <summary>Animate Part / Turn Item: the local axis (Y up, X the flow).</summary>
        [Setting(Role = R.Structural, Logic = L.Reaction, Description = "Turn Item / Animate Part: the local axis, Y (up, the default), X (the flow), Z. View only.")]
        public SimuLean.Signals.VisualAxis Axis = SimuLean.Signals.VisualAxis.Y;
        /// <summary>The tween's easing.</summary>
        [Setting(Role = R.Structural, Logic = L.Reaction, Description = "A visual action's easing: InOut (the default), Linear, In, Out. View only.")]
        public SimuLean.Signals.VisualEase Ease = SimuLean.Signals.VisualEase.InOut;
        /// <summary>Animate Part: back to the rest pose after (same duration).</summary>
        [Setting("Action: return after", Role = R.Structural,
                 Description = "Animate Part: the part goes back to its rest pose after the motion (same duration). View only.")]
        public bool? ReturnAfter;
        /// <summary>A visual action: runs alongside the action before it (else after it).</summary>
        [Setting("Action: with previous", Role = R.Structural,
                 Description = "A visual action: runs alongside the action before it instead of after it. View only.")]
        public bool? WithPrevious;
        /// <summary>Effect: the cue's name.</summary>
        [Setting("Action: effect", Role = R.Structural,
                 Description = "Effect: the cue's name, a particle system or light under the part (Sparks, Spray). View only.")]
        public string Effect;
    }

    /// <summary>
    /// Serializable description of one downtime generator applied to one or more elements (one generator instance per
    /// target). Built by <see cref="DowntimeBuilder"/>. Parameter keys (<see cref="DowntimeKeys"/>, the component's field paths):
    /// <list type="bullet">
    /// <item>common: <c>stateName</c> (state name), <c>mode</c> (Immediate|AfterCurrent), <c>blockInput</c> (bool),
    ///   <c>blockOutput</c> (bool, absent = mode default); a repair crew's <c>repairBy.*</c>.</item>
    /// <item><c>Kind = "Timetable"</c>: <c>rows</c> List&lt;string&gt; of <c>"targetId|start|duration|state|mode|code|reason"</c>
    ///   (empty targetId = every target; start may be a number or a date), <c>overlap</c> (Allow|Serialize|Merge),
    ///   or a <c>dataTable</c> with its columns.</item>
    /// <item><c>Kind = "MtbfMttr"</c>: <c>timeToFailure</c>, <c>timeToRepair</c>, optional <c>firstFailure</c>
    ///   (<see cref="SamplerSpec"/> strings), <c>basis</c> (CalendarTime|BusyTime), <c>busyStates</c> List&lt;string&gt;,
    ///   <c>failureCode</c>.</item>
    /// <item><c>Kind = "Shift"</c>: <c>shiftPattern</c> (<see cref="Downtime.WeeklyShiftPattern"/> text), <c>holidays</c>
    ///   List&lt;string&gt; of dates.</item>
    /// <item><c>Kind = "Periodic"</c>: <c>periodicPeriod</c>, <c>periodicDuration</c>, <c>periodicFirst</c> (default 0),
    ///   optional <c>periodicUntil</c> (numbers; stops start at first, first + period, … before until), <c>allowOverlap</c>
    ///   (bool), <c>periodicCode</c>; default state SCHEDULED_DOWN.</item>
    /// </list>
    /// An unknown <c>mode</c>, <c>basis</c> or <c>overlap</c> fails the build (<see cref="ConfigParameters.Enum{T}"/>).
    /// </summary>
    [Serializable]
    public class DowntimeConfig : IConfigValues
    {
        /// <summary>Its id (unique among its kind; what the model refers to).</summary>
        public string Id { get; set; }
        /// <summary>Its kind: MtbfMttr, Timetable, Shift or Periodic.</summary>
        public string Kind { get; set; } = "MtbfMttr";
        /// <summary>The elements or resource teams it stops (by id).</summary>
        public List<string> TargetIds { get; set; } = new List<string>();
        /// <summary>Its typed settings, read and written by path (<c>timeToFailure</c>,
        /// <c>repairBy.team</c>, <c>rows[0].start</c>); an undeclared path fails naming the closest ones.</summary>
        public DowntimeSettings Settings { get; set; } = new DowntimeSettings();

        /// <summary>An empty downtime.</summary>
        public DowntimeConfig() { }

        /// <summary>A downtime of a kind on its targets.</summary>
        public DowntimeConfig(string id, string kind, params string[] targetIds)
        {
            Id = id; Kind = kind;
            TargetIds.AddRange(targetIds);
        }

        private string Owner => "Downtime '" + Id + "'";

        /// <summary>The setting at the path as <typeparamref name="T"/> (absent or not declared = the default).</summary>
        public T Get<T>(string path, T defaultValue = default(T))
            => ConfigValues.Get(Settings, typeof(DowntimeSettings), path, defaultValue, Owner);

        /// <summary>Writes a setting (converted to its type); an undeclared path or an unknown option fails.</summary>
        public void Set(string path, object value)
        {
            if (Settings == null) Settings = new DowntimeSettings();
            SettingsPaths.SetValue(Settings, path, value, Owner);
        }

        /// <summary>True when the setting has a value.</summary>
        public bool Has(string path) => TryGet(path, out _);

        /// <summary>The setting's value as stored (false when absent or not declared).</summary>
        public bool TryGet(string path, out object value) => ConfigValues.TryGet(Settings, typeof(DowntimeSettings), path, Owner, out value);

        /// <summary>Clears a setting (its default applies again).</summary>
        public void Remove(string path) => ConfigValues.Remove(Settings, typeof(DowntimeSettings), path, Owner);

        /// <summary>Every setting given, as (path, value).</summary>
        public IEnumerable<(string path, object value)> Values() => SettingsPaths.Values(Settings);
    }

    /// <summary>
    /// Reads a value from a config parameter bag, the same way for elements, connections and downtimes: missing or
    /// null = <c>defaultValue</c>; a value of another primitive type is converted (configs loaded from JSON carry
    /// <c>long</c> / <c>double</c>, invariant culture); any other mismatch throws <see cref="FormatException"/>
    /// naming the key, instead of silently using the default.
    /// </summary>
    public static class ConfigParameters
    {
        /// <summary>An option of a config by name (one rule for every enum key): empty = <paramref name="fallback"/>,
        /// any case; an unknown name fails the build naming <paramref name="owner"/>, the key and the options.</summary>
        public static T Enum<T>(string text, T fallback, string owner, string key) where T : struct
        {
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            if (System.Enum.TryParse(text.Trim(), true, out T v) && System.Enum.IsDefined(typeof(T), v)) return v;
            throw new FormatException($"{owner}: unknown {key} '{text}' ({string.Join(", ", System.Enum.GetNames(typeof(T)))}).");
        }

        /// <summary>A value of a dictionary converted to <typeparamref name="T"/> (absent or null = the default).</summary>
        public static T Get<T>(IDictionary<string, object> parameters, string key, T defaultValue = default(T))
        {
            if (parameters == null || !parameters.TryGetValue(key, out object v) || v == null) return defaultValue;
            if (v is T t) return t;
            try
            {
                if (v is IConvertible && (typeof(T).IsPrimitive || typeof(T) == typeof(string)))
                    return (T)Convert.ChangeType(v, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
                // an array of another element type (a model read from JSON: [1, 2] is an int[]): converted item by item
                if (typeof(T).IsArray && typeof(T).GetElementType().IsPrimitive && v is System.Collections.IList items && !(v is string))
                {
                    Type et = typeof(T).GetElementType();
                    var arr = Array.CreateInstance(et, items.Count);
                    for (int i = 0; i < items.Count; i++)
                        arr.SetValue(Convert.ChangeType(items[i], et, System.Globalization.CultureInfo.InvariantCulture), i);
                    return (T)(object)arr;
                }
            }
            catch (Exception e) when (e is FormatException || e is InvalidCastException || e is OverflowException)
            {
                throw new FormatException($"Parameter '{key}': '{v}' is not a {typeof(T).Name}.", e);
            }
            throw new FormatException($"Parameter '{key}': expected {typeof(T).Name}, found {v.GetType().Name}.");
        }
    }
}
