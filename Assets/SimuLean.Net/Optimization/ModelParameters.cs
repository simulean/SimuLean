using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using SimuLean.Serialization;

namespace SimuLean.Optimization
{
    /// <summary>The scope of a factor path (<c>[scope:]Owner.key</c>, the lower-case name; element when omitted). Data =
    /// a data table's source per level (<c>data:Table.file</c> / <c>.sql</c>), not a catalog key. Network = the transport
    /// network: its own keys under the owner <c>network</c> (<c>network:network.nodeCapacity</c>), a node's by its id
    /// (<c>network:N3.capacity</c>), a track's by its ends (<c>network:N1-N2.capacity</c>). List = a list's default order
    /// (<c>list:Orders.orderBy</c>, <c>list:Orders.descending</c>).</summary>
    public enum ParameterScope { Element, Team, Downtime, Reaction, Data, Network, List }

    /// <summary>How a parameter's value is stored in the config (how a candidate's value is written back).</summary>
    public enum ValueEncoding
    {
        /// <summary>An <c>int</c> (vector: <c>int[]</c>).</summary>
        Integer,
        /// <summary>A <c>double</c> (vector: <c>double[]</c>).</summary>
        Real,
        Bool,
        /// <summary>A text, one of the options.</summary>
        Choice,
        /// <summary>Numbers in a text separated by <c>|</c>.</summary>
        NumberList,
        /// <summary>A team's number of members (extra members copy the last one).</summary>
        Members,
        /// <summary>A number (array) of the user properties (the name after the dot of the key).</summary>
        Property,
        /// <summary>A text written as given (<see cref="TextSettingParameter"/>): a declared expression or a choice among
        /// another key's records written in place. No range and no options of its own: the texts to try are always given.</summary>
        Text,
    }

    /// <summary>
    /// Something of a model that can be a parameter, as the catalog found it in the config: the key, its kind and length
    /// (a number, a vector, a choice, a yes / no), how it is stored, its current value and a suggested range.
    /// </summary>
    public sealed class ParameterInfo
    {
        /// <summary>Unique within its owner: the config key — a field path (a distribution's number: its field,
        /// e.g. <c>setup.time.uniformMax</c>; a user property: <c>properties.name</c>).</summary>
        public string Key { get; set; }
        public string Label { get; set; }
        public VariableKind Kind { get; set; } = VariableKind.Real;
        public ValueEncoding Encoding { get; set; } = ValueEncoding.Real;
        /// <summary>Values: 1, or the items of a vector.</summary>
        public int Length { get; set; } = 1;
        /// <summary>True for a list setting, whatever it holds now: a list of one number is written back as a list.</summary>
        public bool IsList { get; set; }
        /// <summary>The options of a choice.</summary>
        public IReadOnlyList<string> Options { get; set; } = Array.Empty<string>();
        /// <summary>The config key that stores it (= <see cref="Key"/> except for a user property).</summary>
        public string ConfigKey { get; set; }
        /// <summary>The current value (the first one of a vector; a choice's option index).</summary>
        public double Current { get; set; }
        /// <summary>The current value as text (all values of a vector; a choice's option).</summary>
        public string CurrentText { get; set; } = "";
        public double Min { get; set; }
        public double Max { get; set; }

        public bool IsNumber => !IsText && (Kind == VariableKind.Integer || Kind == VariableKind.Real) && Length == 1;

        /// <summary>A text setting (<see cref="ValueEncoding.Text"/>): its current text is shown, the texts to try are given
        /// by the user (a study's levels, an optimiser's options); the numeric search never builds a variable of it.</summary>
        public bool IsText => Encoding == ValueEncoding.Text;

        /// <summary>The decision variable of this parameter (numbers in [min, max]; a choice over every option; a yes / no).
        /// A text setting has none: it is varied over given texts (<see cref="TextSettingParameter"/>).</summary>
        public DecisionVariable Variable(string name, double min, double max)
        {
            if (IsText) throw new ArgumentException(TextSettingParameter.NeedsTexts(name, CurrentText));
            switch (Kind)
            {
                case VariableKind.Integer: return DecisionVariable.Integer(name, (int)Math.Ceiling(min), (int)Math.Floor(max), Length);
                case VariableKind.Real: return DecisionVariable.Real(name, min, max, Length);
                case VariableKind.Choice: return DecisionVariable.Choice(name, Options);
                case VariableKind.Binary: return DecisionVariable.Binary(name, Length);
            }
            throw new ArgumentException($"Parameter '{name}': {Kind} is not a config parameter.");
        }

        public override string ToString() => $"{Label} ({Key}) = {CurrentText}";
    }

    /// <summary>
    /// What a model offers to parameterise — every key of every element, team and downtime config, as its
    /// <see cref="ParameterSchema"/> and the value's type say (nothing to list by hand) — plus schedule tables.
    /// <see cref="Undecided"/> names the keys no schema decides (a test keeps it empty).
    /// </summary>
    public static class ModelParameterCatalog
    {
        /// <summary>The name of a member added to <paramref name="team"/>: team_n, the first n no member has
        /// (n = count + 1 could repeat a name after members were removed or renamed).</summary>
        public static string NewMemberName(ResourceTeamConfig team)
        {
            string prefix = (team.Name ?? team.Id) + "_";
            for (int n = team.Members.Count + 1; ; n++)
                if (!team.Members.Exists(m => m.Name == prefix + n)) return prefix + n;
        }

        public const string TeamMembers = "members", TeamSpeed = "speed";

        public static IReadOnlyList<ParameterInfo> ForElement(ElementConfig element, ElementHandlerRegistry registry = null)
            => element == null ? new List<ParameterInfo>()
             : Offered(Describe(ElementBag(element), SchemaOf(element, registry), null, element.Settings?.GetType() ?? typeof(ElementSettings)),
                       ElementBag(element), ParameterScope.Element, element.Settings?.GetType());

        public static IReadOnlyList<ParameterInfo> ForTeam(ResourceTeamConfig team)
            => team == null ? new List<ParameterInfo>()
             : Offered(Describe(new TeamBag(team), ParameterSchema.Team, null, typeof(ResourceTeamConfig)), new TeamBag(team), ParameterScope.Team);

        public static IReadOnlyList<ParameterInfo> ForDowntime(DowntimeConfig downtime)
            => downtime == null ? new List<ParameterInfo>()
             : Offered(Describe(new SettingsBag(downtime), ParameterSchema.Downtime, null, typeof(DowntimeSettings)), new SettingsBag(downtime), ParameterScope.Downtime,
                       typeof(DowntimeSettings));

        /// <summary>A reaction's parameters: <c>enabled</c>, its actions' plain numbers and stop durations.</summary>
        public static IReadOnlyList<ParameterInfo> ForReaction(ReactionConfig reaction)
            => reaction == null ? new List<ParameterInfo>() : Describe(new SettingsBag(reaction), ParameterSchema.Reaction, null, typeof(ReactionSettings));

        /// <summary>The kind of an element's configuration key as its schema declares it: <c>structural</c> (a name, a
        /// reference, a table: never a study factor), <c>file</c> (varied by file levels), <c>choice</c>, <c>numberList</c>,
        /// <c>properties</c>, <c>expression</c>; null for a key decided by its value's type (a number, a bool, a number array:
        /// a factor). A list record's key is read by its pattern (<c>tasks[2].duration</c> → <c>tasks[].duration</c>).</summary>
        public static string KindOf(ElementConfig element, string key)
        {
            var entry = element == null ? null : SchemaOf(element, null).Find(key);
            if (entry == null) return null;
            string rule = entry.Rule.ToString();
            return char.ToLowerInvariant(rule[0]) + rule.Substring(1);
        }

        /// <summary>True when an element's key can never be a study factor (<see cref="KindOf"/> structural).</summary>
        public static bool IsStructural(ElementConfig element, string key) => KindOf(element, key) == "structural";

        /// <summary>The owner of the transport network's own keys (<c>network:network.nodeCapacity</c>).</summary>
        public const string NetworkOwner = "network";

        /// <summary>A track's owner name in a factor path: its ends, <c>From-To</c> (<c>network:N1-N2.capacity</c>).</summary>
        public static string TrackName(NetworkTrackConfig t) => (t?.From ?? "") + "-" + (t?.To ?? "");

        /// <summary>The parameters of the transport network (<paramref name="owner"/> = <see cref="NetworkOwner"/>: its
        /// <c>segmentCapacity</c> and <c>nodeCapacity</c>), of one of its nodes (by id: <c>capacity</c>) or of one of its
        /// tracks (by <see cref="TrackName"/>: <c>capacity</c>, <c>length</c>, <c>bidirectional</c>, <c>type</c>, <c>maxSpeed</c>)
        /// or of a class of tracks (by id: <c>maxSpeed</c>, <c>speedFactor</c>). Empty without a network.</summary>
        public static IReadOnlyList<ParameterInfo> ForNetwork(SimulationConfig model, string owner = NetworkOwner)
            => model?.Network == null ? new List<ParameterInfo>() : Describe(new NetworkBag(model.Network, owner), ParameterSchema.Network, null);

        /// <summary>The parameters of a list (by name or id): its default order — <c>orderBy</c> (a field or expression; empty
        /// = push order, first in first out; <c>pushTime</c> with <c>descending</c> = last in, first out) and
        /// <c>descending</c>.</summary>
        public static IReadOnlyList<ParameterInfo> ForList(SimulationConfig model, string list)
            => Describe(new ListBag(ListNamed(model, list)), ParameterSchema.List, null);

        /// <summary>The list of this name, else of this id.</summary>
        public static ListConfig ListNamed(SimulationConfig model, string name)
            => model?.Lists?.Find(l => l != null && l.Name == name) ?? model?.Lists?.Find(l => l != null && l.Id == name)
               ?? throw new ArgumentException($"Parameter: no list '{name}' in the model." +
                                              NameSuggestions.DidYouMean(name, (model?.Lists ?? new List<ListConfig>()).Where(l => l?.Name != null).Select(l => l.Name).ToList()));

        /// <summary>The owner names of the network scope: <see cref="NetworkOwner"/>, every node id, track name,
        /// zone id and track profile id.</summary>
        public static IEnumerable<string> NetworkOwners(SimulationConfig model)
        {
            if (model?.Network == null) yield break;
            yield return NetworkOwner;
            foreach (var n in model.Network.Nodes) if (!string.IsNullOrEmpty(n?.Id)) yield return n.Id;
            foreach (var t in model.Network.Tracks) if (t != null) yield return TrackName(t);
            foreach (var z in model.Network.Zones ?? new List<NetworkZoneConfig>()) if (!string.IsNullOrEmpty(z?.Id)) yield return z.Id;
            foreach (var p in model.Network.Profiles ?? new List<NetworkProfileConfig>()) if (!string.IsNullOrEmpty(p?.Id)) yield return p.Id;
        }

        /// <summary>The parameters of <paramref name="owner"/> (an element / team name, a downtime id) in a model — those its
        /// current settings use (the chosen distribution's, the team's travel mode's), labelled by their role.</summary>
        public static IReadOnlyList<ParameterInfo> For(SimulationConfig model, ParameterScope scope, string owner)
        {
            var bag = Bag(model, scope, owner);
            var offered = Offered(Describe(bag, Schema(model, scope, owner), null, SettingsTypeOf(model, scope, owner)), bag, scope,
                                  scope == ParameterScope.Element ? FindElement(model, owner).Settings?.GetType()
                                  : scope == ParameterScope.Downtime ? typeof(DowntimeSettings) : null);
            if (scope == ParameterScope.Element) BoundOutputIndexes(offered, model, FindElement(model, owner));
            return offered;
        }

        // an output index (a fallback output) ranges over the element's outputs: −1 (none) to its last connection
        private static void BoundOutputIndexes(List<ParameterInfo> offered, SimulationConfig model, ElementConfig element)
        {
            var schema = SchemaOf(element, null);
            int outputs = -1;
            foreach (var p in offered)
            {
                if (!p.IsNumber || !schema.IsOutputIndex(p.ConfigKey ?? p.Key)) continue;
                if (outputs < 0)
                {
                    outputs = 0;
                    foreach (var c in model.Connections)
                        if (c != null && c.SourceId == element.Id && (string.IsNullOrEmpty(c.ConnectionType) || c.ConnectionType == "General")) outputs++;
                }
                p.Min = -1;
                p.Max = Math.Max(-1, outputs - 1);
            }
        }

        /// <summary>Every parameter of <paramref name="owner"/>, also those its current settings ignore (resolving a saved
        /// parameter keeps working when, e.g., the distribution was changed).</summary>
        internal static IReadOnlyList<ParameterInfo> ForAll(SimulationConfig model, ParameterScope scope, string owner)
            => Describe(Bag(model, scope, owner), Schema(model, scope, owner), null, SettingsTypeOf(model, scope, owner));

        /// <summary>The parameter <paramref name="key"/> of <see cref="ForAll"/> (null = none), without describing the others:
        /// an owner may have thousands of keys (a source's rate table), and a study resolves its factors one by one.</summary>
        internal static ParameterInfo Named(SimulationConfig model, ParameterScope scope, string owner, string key)
        {
            ParameterInfo info = null;
            foreach (var p in Describe(Bag(model, scope, owner), Schema(model, scope, owner), null, SettingsTypeOf(model, scope, owner), key ?? ""))
                if (p.Key == key) info = p;
            return info;
        }

        /// <summary>The keys of a model that no schema decides ("type.key" / "team.Property" / "downtime.key"): each must
        /// become a parameter or be declared (<see cref="ParameterSchema"/>).</summary>
        public static IReadOnlyList<string> Undecided(SimulationConfig model, ElementHandlerRegistry registry = null)
        {
            var list = new List<string>();
            foreach (var e in model.Elements) Describe(ElementBag(e), SchemaOf(e, registry), k => list.Add(e.Type + "." + k));
            foreach (var t in model.ResourceTeams) Describe(new TeamBag(t), ParameterSchema.Team, k => list.Add("team." + k));
            foreach (var d in model.Downtimes) Describe(new SettingsBag(d), ParameterSchema.Downtime, k => list.Add("downtime." + d.Kind + "." + k));
            foreach (var r in model.Reactions) Describe(new SettingsBag(r), ParameterSchema.Reaction, k => list.Add("reaction." + k));
            foreach (string owner in NetworkOwners(model))
                Describe(new NetworkBag(model.Network, owner), ParameterSchema.Network, k => list.Add("network." + k));
            foreach (var l in model.Lists) if (l != null) Describe(new ListBag(l), ParameterSchema.List, k => list.Add("list." + k));
            return list;
        }

        /// <summary>Rows of an element's schedule table (0 = none): the length of sequence / per-row parameters.</summary>
        public static int ScheduleRows(ElementConfig element)
        {
            var table = element?.Get<Dictionary<string, List<string>>>("arrivalsTable");
            if (table == null || table.Count == 0) return 0;
            foreach (var col in table.Values) return col.Count;
            return 0;
        }

        // ── what the current settings use, and labels by role ────────────

        /// <summary>The fields of each distribution (<see cref="SamplerSettings"/>): the keys after a distribution's path
        /// (<c>delayStrategy.uniformMin</c>, <c>setup.time.uniformMin</c>, a downtime's <c>timeToFailure.exponentialMean</c>).</summary>
        internal static Dictionary<string, string[]> FlatSamplerKeys => SamplerSpec.Fields;

        // an Expression distribution's formula is its one field (a text: SamplerSpec writes it apart from the numbers)
        private const string ExpressionLeaf = "expression";

        /// <summary>The flat keys a distribution of <paramref name="type"/> uses (null for an unknown type).</summary>
        internal static string[] LeavesOf(string type)
            => type == "Expression" ? new[] { ExpressionLeaf } : FlatSamplerKeys.TryGetValue(type, out var keys) ? keys : null;

        /// <summary>The label of a distribution setting of an element (its <see cref="SettingAttribute"/> label: "Service
        /// time", "Setup time"), else its path in words.</summary>
        private static string SamplerRole(Type settingsType, string field)
        {
            SettingsPaths.Member m = null;
            try { if (settingsType != null) m = SettingsPaths.Resolve(settingsType, field); } catch (ArgumentException) { }
            var a = m == null ? null : (SettingAttribute)Attribute.GetCustomAttribute(m.Field, typeof(SettingAttribute));
            return a?.Label ?? Humanize(System.Text.RegularExpressions.Regex.Replace(field, @"[\.\[\]]+", " ").Trim());
        }

        /// <summary>A flat sampler key <c>field.leaf</c> (a distribution's field after the sampler's own field, which has a
        /// <c>field.strategyType</c> in <paramref name="has"/>): true with both parts.</summary>
        private static bool IsFlatSamplerKey(string key, Func<string, bool> has, out string field, out string leaf)
        {
            field = leaf = null;
            int dot = key.LastIndexOf('.');
            if (dot <= 0) return false;
            field = key.Substring(0, dot); leaf = key.Substring(dot + 1);
            if (leaf == "strategyType" || !has(ElementBuildHelpers.SamplerKey(field, "strategyType"))) return false;
            if (leaf == ExpressionLeaf) return true;
            foreach (var keys in FlatSamplerKeys.Values) if (Array.IndexOf(keys, leaf) >= 0) return true;
            return false;
        }

        /// <summary>The team properties each travel mode uses (the others are not offered).</summary>
        private static readonly Dictionary<string, string[]> TravelKeys = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            [""] = new string[0], ["Abstract"] = new string[0],
            ["Network"] = new[] { "speed", "speedLoaded", "routeBy", "traffic", "trafficDeadlocks", "turnTime", "vehicleLength", "vehicleGap", "rerouteAtCrossings", "rerouteRetry", "returnHome" },
            ["Matrix"] = new[] { "speed", "speedLoaded", "returnHome" },
            ["Straight"] = new[] { "speed", "speedLoaded", "returnHome" }, ["Grid"] = new[] { "speed", "speedLoaded", "returnHome" },
            ["Axes"] = new[] { "axisSpeed", "axisAccel", "axesSequential", "returnHome" },
            ["Calibrated"] = new[] { "speed", "returnHome" },
        };
        private static readonly string[] TravelOnly =
            { "speed", "speedLoaded", "routeBy", "traffic", "trafficDeadlocks", "turnTime", "vehicleLength", "vehicleGap", "rerouteAtCrossings", "rerouteRetry", "axisSpeed", "axisAccel", "axesSequential", "returnHome" };

        /// <summary>
        /// What is offered of a described list: an element's flat sampler keys only for its chosen distribution, labelled by
        /// the sampler's role ("Service time", "Inter-arrival time — Uniform min"); a team's travel properties only for its
        /// travel mode.
        /// </summary>
        private static List<ParameterInfo> Offered(List<ParameterInfo> list, IConfigBag bag, ParameterScope scope, Type settingsType = null)
        {
            if (scope == ParameterScope.Team)
            {
                string travel = bag.Get("travel") as string ?? "";
                if (!TravelKeys.TryGetValue(travel, out var used)) return list;   // an unknown mode: offer everything
                return list.FindAll(p => Array.IndexOf(TravelOnly, p.ConfigKey ?? p.Key) < 0 || Array.IndexOf(used, p.ConfigKey ?? p.Key) >= 0);
            }
            if (scope != ParameterScope.Element && scope != ParameterScope.Downtime) return list;

            var present = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in bag.Entries) present.Add(e.key);
            var schema = scope == ParameterScope.Element || settingsType != null ? ParameterSchema.Of(settingsType ?? typeof(ElementSettings)) : null;
            var offered = new List<ParameterInfo>();
            foreach (var p in list)
            {
                string key = p.ConfigKey ?? p.Key;
                if (!AppliesNow(schema, key, bag)) continue;   // a key of a mode its group is not in (a routing's other keys)
                if (!IsFlatSamplerKey(key, present.Contains, out string field, out string leaf)) { offered.Add(p); continue; }
                string type = bag.Get(ElementBuildHelpers.SamplerKey(field, "strategyType")) as string ?? "Constant";
                var keys = LeavesOf(type);
                if (keys == null || Array.IndexOf(keys, leaf) < 0) continue;   // not used by the chosen distribution
                string role = SamplerRole(settingsType, field);
                p.Label = type == "Constant" ? role : role + " — " + p.Label;
                offered.Add(p);
            }
            return offered;
        }

        // a key offered only while its LogicWhen holds (SettingAttribute.OfferOnlyWhen): its siblings read from the config
        private static bool AppliesNow(ParameterSchema schema, string key, IConfigBag bag)
        {
            var when = schema?.OfferedWhen(key);
            if (when == null) return true;
            string prefix = key.Substring(0, key.LastIndexOf('.') + 1);
            return SimuLean.Logic.ModelLogic.Applies(when.Value.when, when.Value.group, sibling => bag.Get(prefix + sibling.Key));
        }

        /// <summary>
        /// When <paramref name="key"/> is a key of a distribution of <paramref name="owner"/> (an element, a team, a downtime)
        /// that its type does not use (<c>delayStrategy.uniformMin</c> while the service time is Constant), the type it has;
        /// null otherwise. A study factor on such a key changes nothing.
        /// </summary>
        public static string InactiveSamplerKey(SimulationConfig model, ParameterScope scope, string owner, string key)
        {
            string typeKey = DistributionKeys.TypeKeyOf(model, scope, owner, key);
            if (typeKey == null) return null;
            return Bag(model, scope, owner).Get(typeKey) is string type && LeavesOf(type) != null && !DistributionKeys.Uses(type, key) ? type : null;
        }

        // ── the catalog ──────────────────────────────────────────────────

        private static ParameterSchema SchemaOf(ElementConfig e, ElementHandlerRegistry registry)
        {
            // the settings class is the one declaration: its schema by reflection
            return ParameterSchema.Of(e?.Settings?.GetType() ?? typeof(ElementSettings));
        }

        private static ParameterSchema Schema(SimulationConfig model, ParameterScope scope, string owner)
            => scope == ParameterScope.Element ? SchemaOf(FindElement(model, owner), null)
             : scope == ParameterScope.Team ? ParameterSchema.Team
             : scope == ParameterScope.Reaction ? ParameterSchema.Reaction
             : scope == ParameterScope.Downtime ? ParameterSchema.Downtime
             : scope == ParameterScope.Network ? ParameterSchema.Network
             : scope == ParameterScope.List ? ParameterSchema.List
             : throw new ArgumentException($"Parameter: a {scope} factor has no catalog keys (data:Table.file / data:Table.sql).");

        /// <summary>
        /// True when <paramref name="key"/> of <paramref name="owner"/> is a declared text setting a study may vary by its
        /// texts (<see cref="TextSettingParameter"/>): a text whose schema rule is an expression (a resource use's priority), a name
        /// the machine resolves (a team's <c>planner</c>)
        /// or a choice among another key's records (a team's <c>requestOrder</c>, whose value may be a definition written in
        /// place). Never a structural key (a name, a reference: a study or an optimiser must not vary those), a fixed-option
        /// choice (its options are the levels a study may give), a file (varied by its own parameters) or a key that is not
        /// a text. False for an unknown owner or key.
        /// </summary>
        public static bool IsTextSetting(SimulationConfig model, ParameterScope scope, string owner, string key)
        {
            try
            {
                if (scope == ParameterScope.Data || scope == ParameterScope.Network || string.IsNullOrWhiteSpace(key)) return false;
                var entry = Schema(model, scope, owner).Find(key);
                if (entry == null) return false;
                if (!IsTextRule(key, entry)) return false;
                if (scope == ParameterScope.List) return Bag(model, scope, owner).Get(key) is string;   // a plain record
                var member = SettingsPaths.Resolve(SettingsTypeOf(model, scope, owner), key);
                return member != null && member.Type == typeof(string);
            }
            catch (ArgumentException) { return false; }
        }

        // the typed settings a scope's keys are paths of (as its schema)
        private static Type SettingsTypeOf(SimulationConfig model, ParameterScope scope, string owner)
            => scope == ParameterScope.Element ? FindElement(model, owner).Settings?.GetType() ?? typeof(ElementSettings)
             : scope == ParameterScope.Team ? typeof(ResourceTeamConfig)
             : scope == ParameterScope.Reaction ? typeof(ReactionSettings)
             : scope == ParameterScope.Network || scope == ParameterScope.List ? null   // plain records: no typed settings
             : typeof(DowntimeSettings);

        /// <summary>
        /// Whether <paramref name="key"/> is a distribution's type (<c>&lt;distribution&gt;.strategyType</c>, e.g.
        /// <c>setup.time.strategyType</c>). The catalog offers it as a choice of the numeric distributions; a study that gives
        /// the level <c>Expression</c> — with the formula as another factor — sets it as a text (<see cref="TextSettingParameter"/>):
        /// an optimiser never picks a formula it was not given.
        /// </summary>
        public static bool IsDistributionType(SimulationConfig model, ParameterScope scope, string owner, string key)
        {
            const string suffix = ".strategyType";
            if (scope == ParameterScope.Data || scope == ParameterScope.Network || scope == ParameterScope.List || string.IsNullOrEmpty(key) || !key.EndsWith(suffix, StringComparison.Ordinal)) return false;
            try { return SettingsPaths.Resolve(SettingsTypeOf(model, scope, owner), key.Substring(0, key.Length - suffix.Length))?.Type == typeof(SamplerSettings); }
            catch (ArgumentException) { return false; }
        }

        /// <summary>The current text of a text setting (<see cref="IsTextSetting"/>; empty when it is not set).</summary>
        public static string TextSetting(SimulationConfig model, ParameterScope scope, string owner, string key)
            => Bag(model, scope, owner).Get(key) as string ?? "";

        /// <summary>Writes a text setting (<see cref="IsTextSetting"/>) of <paramref name="owner"/> in <paramref name="config"/>.</summary>
        internal static void SetTextSetting(SimulationConfig config, ParameterScope scope, string owner, string key, string text)
            => Bag(config, scope, owner).Set(key, text);

        internal static IConfigBag Bag(SimulationConfig model, ParameterScope scope, string owner)
        {
            switch (scope)
            {
                case ParameterScope.Element: return ElementBag(FindElement(model, owner));
                case ParameterScope.Team:
                    return new TeamBag(TeamNamed(model, owner));
                case ParameterScope.Reaction:
                    return new SettingsBag(model.Reactions.Find(r => r.Id == owner)
                                           ?? throw new ArgumentException($"Parameter: no reaction '{owner}' in the model."));
                case ParameterScope.Data:
                    throw new ArgumentException("Parameter: a data factor has no catalog keys (data:Table.file / data:Table.sql).");
                case ParameterScope.Network:
                    return new NetworkBag(model.Network ?? throw new ArgumentException("Parameter: the model has no transport network."), owner);
                case ParameterScope.List:
                    return new ListBag(ListNamed(model, owner));
                default:
                    return new SettingsBag(model.Downtimes.Find(d => d.Id == owner)
                                           ?? throw new ArgumentException($"Parameter: no downtime '{owner}' in the model."));
            }
        }

        private static ElementConfig FindElement(SimulationConfig model, string name)
            => ElementNamed(model, name, "Parameter");

        /// <summary>The element of this name — an error when there is none (with the closest names) or several
        /// (a factor changed the first of two silently).</summary>
        public static ElementConfig ElementNamed(SimulationConfig model, string name, string what = "Parameter")
        {
            var all = model.Elements.FindAll(x => x.Name == name);
            if (all.Count == 1) return all[0];
            if (all.Count > 1) throw new ArgumentException($"{what}: {all.Count} elements are named '{name}' ({string.Join(", ", all.ConvertAll(x => x.Id))}): give them different names.");
            throw new ArgumentException($"{what}: no element '{name}' in the model." + ScopeHint(model, name) +
                                        NameSuggestions.DidYouMean(name, model.Elements.ConvertAll(x => x.Name)));
        }

        /// <summary>" 'X' is a resource team: …" when the name is a team, downtime or reaction: their keys are reached
        /// through the scope prefix (<c>team:X.members</c>); a bare owner only finds elements.</summary>
        private static string ScopeHint(SimulationConfig model, string name)
        {
            var team = model.ResourceTeams?.Find(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase) || t.Id == name);
            if (team != null) return $" '{name}' is a resource team: write 'team:{team.Name}.<key>' (team:{team.Name}.members).";
            var downtime = model.Downtimes?.Find(d => string.Equals(d.Id, name, StringComparison.OrdinalIgnoreCase));
            if (downtime != null) return $" '{name}' is a downtime: write 'downtime:{downtime.Id}.<key>'.";
            var reaction = model.Reactions?.Find(r => string.Equals(r.Id, name, StringComparison.OrdinalIgnoreCase));
            if (reaction != null) return $" '{name}' is a reaction: write 'reaction:{reaction.Id}.<key>'.";
            // the transport network (its scene object has its own name; a node is named by its id)
            if (model.Network != null && ((name ?? "").IndexOf("network", StringComparison.OrdinalIgnoreCase) >= 0
                                          || model.Network.Nodes.Exists(n => n?.Id == name)))
                return $" The transport network's keys are in the network scope: 'network:{NetworkOwner}.nodeCapacity' (segmentCapacity), " +
                       "a node's 'network:<node>.capacity', a track's 'network:<From>-<To>.capacity' (length, bidirectional, type).";
            return "";
        }

        /// <summary>The resource team of this id, else of this name (unique).</summary>
        public static ResourceTeamConfig TeamNamed(SimulationConfig model, string name, string what = "Parameter")
        {
            var byId = model.ResourceTeams.Find(t => t.Id == name);
            if (byId != null) return byId;
            var all = model.ResourceTeams.FindAll(t => t.Name == name);
            if (all.Count == 1) return all[0];
            if (all.Count > 1) throw new ArgumentException($"{what}: {all.Count} resource teams are named '{name}': give them different names.");
            throw new ArgumentException($"{what}: no resource team '{name}' in the model." + NameSuggestions.DidYouMean(name, model.ResourceTeams.ConvertAll(t => t.Name)));
        }

        private static IConfigBag ElementBag(ElementConfig e) => new SettingsBag(e);

        /// <param name="settingsType">The typed settings the keys are paths of: with it, the declared text settings left
        /// unset are listed too (<see cref="UnsetTexts"/>); without it (<see cref="Undecided"/>), only the keys given.</param>
        /// <param name="only">Describes the entries this parameter key may come from and no other (null = all): the entry of
        /// that key, or the records it is a part of (<c>properties.beds</c> of <c>properties</c>).</param>
        private static List<ParameterInfo> Describe(IConfigBag bag, ParameterSchema schema, Action<string> undecided, Type settingsType = null, string only = null)
        {
            var list = new List<ParameterInfo>();
            foreach (var (key, value) in bag.Entries)
            {
                if (only != null && key != only && !(only.Length > key.Length && only[key.Length] == '.' && only.StartsWith(key, StringComparison.Ordinal))) continue;
                var entry = schema.Find(key);
                if (entry != null)
                {
                    switch (entry.Rule)
                    {
                        case ParameterSchema.Rule.Structural:
                        case ParameterSchema.Rule.File: break;   // a file is varied by its levels (Study), not by the catalog
                        case ParameterSchema.Rule.Choice:
                        {
                            // fixed options, or the names of another key's records (ChoiceFrom)
                            var options = entry.Options ?? ParameterSchema.RecordNames(bag.Get(entry.OptionsKey));
                            int i = Array.IndexOf(options, value as string);
                            if (i >= 0) list.Add(Refined(schema, new ParameterInfo
                            {
                                Key = key, Kind = VariableKind.Choice, Encoding = ValueEncoding.Choice, Options = options,
                                Current = i, CurrentText = (string)value, Min = 0, Max = options.Length - 1,
                            }));
                            // a definition written in place (a request order '|priority desc', none): a text setting
                            else if (entry.OptionsKey != null && value is string inPlace && IsTextRule(key, entry)) list.Add(TextInfo(schema, key, inPlace));
                            break;
                        }
                        case ParameterSchema.Rule.Expression:
                        {
                            // a number already (a reaction's value): offered by its type
                            if (!(value is string))
                            {
                                var number = Infer(schema, key, value);
                                if (number != null) list.Add(number);
                                break;
                            }
                            // a constant: one number written back as the expression's text (NumberList of one)
                            if (value is string text && double.TryParse(text.Trim(), System.Globalization.NumberStyles.Float,
                                                                        System.Globalization.CultureInfo.InvariantCulture, out double constant))
                                list.Add(Vector(schema, key, new[] { constant }, false, ValueEncoding.NumberList));
                            // one that reads the item or the model: a text setting
                            else if (value is string expression && IsTextRule(key, entry)) list.Add(TextInfo(schema, key, expression));
                            break;
                        }
                        case ParameterSchema.Rule.Order:
                        case ParameterSchema.Rule.MachineName: if (value is string named) list.Add(TextInfo(schema, key, named)); break;
                        case ParameterSchema.Rule.Properties: list.AddRange(PropertyParts(schema, key, value)); break;
                        case ParameterSchema.Rule.NumberList:
                        {
                            var numbers = SplitNumbers(value as string);
                            if (numbers != null && numbers.Length > 0)
                                list.Add(Vector(schema, key, numbers, entry.Integer, ValueEncoding.NumberList));
                            break;
                        }
                    }
                    continue;
                }
                var info = Infer(schema, key, value);
                if (info != null) list.Add(info);
                else undecided?.Invoke(key);
            }
            if (settingsType != null && undecided == null) list.AddRange(UnsetTexts(bag, schema, settingsType, list, only));
            return list;
        }

        private static ParameterInfo TextInfo(ParameterSchema schema, string key, string current)
            => Refined(schema, new ParameterInfo { Key = key, Kind = VariableKind.Choice, Encoding = ValueEncoding.Text, CurrentText = current ?? "" });

        /// <summary>True for a key whose value is a text setting (<see cref="IsTextSetting"/>): an expression, a planner's name, an order or a choice
        /// among another key's records, of the owner itself or one of its groups. Never a structural key (a name, a
        /// reference: no study varies those) nor a record's field (<c>actions[0].value</c>, <c>tasks[1].…</c>: a list's
        /// records are not factors).</summary>
        private static bool IsTextRule(string key, ParameterSchema.Entry entry)
            => entry != null && !(key ?? "").Contains("[")
               && (entry.Rule == ParameterSchema.Rule.Expression || entry.Rule == ParameterSchema.Rule.MachineName || entry.Rule == ParameterSchema.Rule.Order || (entry.Rule == ParameterSchema.Rule.Choice && entry.OptionsKey != null));

        /// <summary>
        /// The declared text settings left unset (empty) where they would apply: a key of a group the owner has (an
        /// element's <c>processBy.priority</c> once it has a process team), and a team's own (<c>requestOrder</c>) — so a
        /// study, the Experimenter and the Optimizer can name them; and the order of its tasks. Not a record's (<c>tasks[].…</c>) nor an element's
        /// top-level keys (conditions and labels the element does not use).
        /// </summary>
        private static IEnumerable<ParameterInfo> UnsetTexts(IConfigBag bag, ParameterSchema schema, Type settingsType, List<ParameterInfo> listed, string only)
        {
            if (only != null && !IsTextRule(only, schema.Declared(only))) yield break;
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (k, _) in bag.Entries) keys.Add(k);
            foreach (var p in listed) keys.Add(p.ConfigKey ?? p.Key);
            foreach (var kv in schema.Entries)
            {
                string key = kv.Key;
                if (only != null && key != only || keys.Contains(key) || !IsTextRule(key, kv.Value)) continue;
                int dot = key.LastIndexOf('.');
                string group = dot < 0 ? null : key.Substring(0, dot + 1);
                if (group == null ? settingsType != typeof(ResourceTeamConfig) && kv.Value.Rule != ParameterSchema.Rule.Order
                                  : !keys.Any(k => k.StartsWith(group, StringComparison.Ordinal))) continue;
                SettingsPaths.Member member = null;
                try { member = SettingsPaths.Resolve(settingsType, key); } catch (ArgumentException) { }
                if (member?.Type != typeof(string)) continue;
                yield return TextInfo(schema, key, "");
            }
        }

        /// <summary>A key nobody declared: its value's type decides (numbers, bools, number arrays), else null.</summary>
        private static ParameterInfo Infer(ParameterSchema schema, string key, object value)
        {
            switch (value)
            {
                case int i: return Number(schema, key, i, true);
                case long l: return Number(schema, key, l, true);
                case double d: return Number(schema, key, d, false);
                case float f: return Number(schema, key, f, false);
                case bool b:
                    return Refined(schema, new ParameterInfo
                    {
                        Key = key, Kind = VariableKind.Binary, Encoding = ValueEncoding.Bool, Current = b ? 1 : 0,
                        CurrentText = b ? "true" : "false", Min = 0, Max = 1,
                    });
                case int[] ia when ia.Length > 0:
                {
                    var d = new double[ia.Length]; for (int k = 0; k < d.Length; k++) d[k] = ia[k];
                    return Vector(schema, key, d, true, ValueEncoding.Integer);
                }
                case double[] da when da.Length > 0: return Vector(schema, key, da, false, ValueEncoding.Real);
            }
            return null;
        }

        private static ParameterInfo Number(ParameterSchema schema, string key, double current, bool integer)
        {
            var (min, max) = Range(current, integer);
            return Refined(schema, new ParameterInfo
            {
                Key = key, Kind = integer ? VariableKind.Integer : VariableKind.Real, Encoding = integer ? ValueEncoding.Integer : ValueEncoding.Real,
                Current = current, CurrentText = Text(current), Min = min, Max = max,
            });
        }

        private static ParameterInfo Vector(ParameterSchema schema, string key, double[] values, bool integer, ValueEncoding encoding)
        {
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (double v in values) { var (a, b) = Range(v, integer); lo = Math.Min(lo, a); hi = Math.Max(hi, b); }
            var parts = new string[values.Length];
            for (int k = 0; k < parts.Length; k++) parts[k] = Text(values[k]);
            return Refined(schema, new ParameterInfo
            {
                Key = key, Kind = integer ? VariableKind.Integer : VariableKind.Real, Encoding = encoding, Length = values.Length, IsList = true,
                Current = values[0], CurrentText = string.Join(", ", parts), Min = lo, Max = hi,
            });
        }

        /// <summary>Suggested range around a value: integers 1 (0 for a zero or negative value) … max(10, 2 × value); reals
        /// ½ … 2 × value (0 … 1 for zero).</summary>
        private static (double min, double max) Range(double current, bool integer)
        {
            if (integer) return (current >= 1 ? 1 : 0, Math.Max(10, 2 * Math.Ceiling(current)));
            if (current == 0) return (0, 1);
            return (Math.Min(current / 2, current * 2), Math.Max(current / 2, current * 2));
        }

        private static IEnumerable<ParameterInfo> PropertyParts(ParameterSchema schema, string key, object records)
        {
            if (!(records is IEnumerable<PropertySettings> list)) yield break;
            foreach (var rec in list)
            {
                if (rec == null || string.IsNullOrWhiteSpace(rec.Name)) continue;
                double[] numbers = rec.Kind == PropertyValueKind.Number ? new[] { rec.Value }
                                 : rec.Kind == PropertyValueKind.Numbers ? rec.Numbers : null;   // texts, references: not parameters
                if (numbers == null || numbers.Length == 0) continue;
                var info = Vector(schema, key + "." + rec.Name.Trim(), numbers, false, ValueEncoding.Property);
                info.ConfigKey = key;
                info.Label = schema.Refine(info.Key)?.Label ?? "Property " + rec.Name.Trim();
                yield return info;
            }
        }

        private static ParameterInfo Refined(ParameterSchema schema, ParameterInfo info)
        {
            var r = schema.Refine(info.Key);
            info.ConfigKey = info.ConfigKey ?? info.Key;
            info.Label = r?.Label ?? info.Label ?? Humanize(info.Key);
            if (r?.Min != null) info.Min = Math.Max(info.Min, r.Min.Value) <= info.Max ? Math.Max(info.Min, r.Min.Value) : r.Min.Value;
            if (r?.Max != null) info.Max = Math.Max(info.Min, Math.Min(info.Max, r.Max.Value));
            if (info.Max < info.Min) info.Max = info.Min;
            return info;
        }

        private static double[] SplitNumbers(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string[] p = text.Split('|');
            var d = new double[p.Length];
            for (int k = 0; k < p.Length; k++)
                if (!double.TryParse(p[k].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d[k])) return null;
            return d;
        }

        private static double[] ListNumbers(object value)
        {
            if (!(value is IEnumerable items) || value is string) return null;
            var d = new List<double>();
            foreach (var o in items)
            {
                if (!double.TryParse(Convert.ToString(o, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out double x)) return null;
                d.Add(x);
            }
            return d.ToArray();
        }

        internal static string Text(double v) => v.ToString("G6", CultureInfo.InvariantCulture);

        /// <summary><c>maxItems</c> → "Max items", <c>AxisSpeed</c> → "Axis speed".</summary>
        private static string Humanize(string key)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char c in key.Replace('_', ' '))
            {
                if (char.IsUpper(c) && sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append(' ');
                sb.Append(sb.Length == 0 ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        // ── config access ────────────────────────────────────────────────

        /// <summary>The keys and values of a config object, read and written alike (element / downtime bags, team properties).</summary>
        internal interface IConfigBag
        {
            IEnumerable<(string key, object value)> Entries { get; }
            object Get(string key);
            void Set(string key, object value);
        }

        /// <summary>Typed settings by path (an element's, a downtime's, a reaction's): every setting given, read and written
        /// through the config's <c>Get</c> / <c>Set</c> (a value is converted to the setting's type).</summary>
        private sealed class SettingsBag : IConfigBag
        {
            private readonly IConfigValues c;
            private readonly ElementConfig e;
            private readonly Func<IEnumerable<(string, object)>> all;
            public SettingsBag(ElementConfig e) { this.e = e; c = e; all = e.Values; }
            public SettingsBag(DowntimeConfig d) { c = d; all = d.Values; }
            public SettingsBag(ReactionConfig r) { c = r; all = () => WithoutVisualDurations(r); }

            // a visual action's duration changes only what is drawn: never a study factor (its other fields are structural)
            private static IEnumerable<(string, object)> WithoutVisualDurations(ReactionConfig r)
            {
                var actions = r.Settings?.Actions;
                foreach (var (k, v) in r.Values())
                {
                    if (actions != null && k.StartsWith("actions[", StringComparison.Ordinal) && k.EndsWith("].duration", StringComparison.Ordinal)
                        && int.TryParse(k.Substring(8, k.Length - 8 - 10), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int i)
                        && i < actions.Count && actions[i] != null && SimuLean.Signals.ReactionActionKinds.IsVisual(actions[i].Kind))
                        continue;
                    yield return (k, v);
                }
            }
            private IEnumerable<(string, object)> All => all();
            // an option (an enum setting) reads as its name, as a text choice does; the user properties are also one entry
            // (their records, offered by name: properties.<name>)
            public IEnumerable<(string key, object value)> Entries
            {
                get
                {
                    foreach (var (k, v) in new List<(string, object)>(All)) yield return (k, v is Enum ? v.ToString() : v);
                    if (e?.Settings?.Properties != null && e.Settings.Properties.Count > 0) yield return (PropertyRecords.Key, e.Settings.Properties);
                    // the parameters of its choice rules, every one of them (absent ones at the rule's default)
                    if (e?.Settings != null)
                    {
                        var rules = SimuLean.Rules.ChoiceRules.RulesOf(e.Settings);
                        var its = SimuLean.Rules.ChoiceRules.Complete(e.Settings.Rule, rules);
                        if (its.Count > 0) yield return (SimuLean.Rules.ChoiceRules.Key, its);
                    }
                }
            }
            public object Get(string key) => c.TryGet(key, out object v) ? (v is Enum ? v.ToString() : v) : null;
            public void Set(string key, object value)
            {
                if (e?.Settings == null) { c.Set(key, value); return; }
                // another rule, or none: the records were written for the one it had
                var before = SimuLean.Rules.ChoiceRules.NamedBy(e.Settings);
                c.Set(key, value);
                if (before.Count > 0) e.Settings.RuleParametersOf = SimuLean.Rules.ChoiceRules.Replaced(e.Settings.RuleParametersOf, before, SimuLean.Rules.ChoiceRules.NamedBy(e.Settings));
            }
        }

        /// <summary>A team's typed settings by path (<c>team:T.speed</c>, <c>homeNode</c>, <c>jobOnMemberStop</c>, <c>axisSpeed</c>),
        /// its number of members (<c>members</c>) and the members' load / unload times (<c>loadTime</c>,
        /// <c>unloadTime</c>: every member's). The members' own records are not catalog keys.</summary>
        private sealed class TeamBag : IConfigBag
        {
            private readonly ResourceTeamConfig team;
            public TeamBag(ResourceTeamConfig team) { this.team = team; }

            public const string LoadTime = "loadTime", UnloadTime = "unloadTime", PlannerParameters = "plannerParameters";

            public IEnumerable<(string key, object value)> Entries
            {
                get
                {
                    yield return (TeamMembers, team.Members.Count);
                    if (team.Members.Count > 0)
                    {
                        yield return (LoadTime, team.Members[0].LoadTime);
                        yield return (UnloadTime, team.Members[0].UnloadTime);
                    }
                    foreach (var (k, v) in new List<(string, object)>(team.Values()))
                        if (!k.StartsWith("members[", StringComparison.Ordinal)) yield return (k, v is Enum ? v.ToString() : v);
                    // its rules' parameters
                    var ofRules = SimuLean.Rules.ChoiceRules.Complete(team.Rule, new[] { SimuLean.Rules.ChoiceRules.RuleOf(team),
                                                                                         SimuLean.Rules.ChoiceRules.AssignmentRuleOf(team) }.Where(r => r != null));
                    if (ofRules.Count > 0) yield return (SimuLean.Rules.ChoiceRules.Key, ofRules);
                    // its planner's, those it declares: a class; a program says its own only once it runs
                    // (a list of its own: to read the model must not give it the parameters of one planner before it runs another)
                    var its = team.Assignment == SimuLean.Resources.AssignmentMode.Batch
                        ? SimuLean.Planning.FleetPlanners.Complete(team.PlannerParameters, team.Planner) : team.PlannerParameters;
                    if (its != null && its.Count > 0) yield return (PlannerParameters, its);
                }
            }

            public object Get(string key)
            {
                if (key == TeamMembers) return team.Members.Count;
                if (key == LoadTime) return team.Members.Count > 0 ? team.Members[0].LoadTime : 0.0;
                if (key == UnloadTime) return team.Members.Count > 0 ? team.Members[0].UnloadTime : 0.0;
                if (!SettingsPaths.Declares(typeof(ResourceTeamConfig), key))
                    throw SettingsPaths.Unknown(typeof(ResourceTeamConfig), key, "Resource team '" + (team.Name ?? team.Id) + "'");
                return team.TryGet(key, out object v) ? (v is Enum ? v.ToString() : v) : null;
            }

            public void Set(string key, object value)
            {
                if (key == TeamMembers) { Resize(Convert.ToInt32(value, CultureInfo.InvariantCulture)); return; }
                if (key == LoadTime) { foreach (var m in team.Members) m.LoadTime = Convert.ToDouble(value, CultureInfo.InvariantCulture); return; }
                if (key == UnloadTime) { foreach (var m in team.Members) m.UnloadTime = Convert.ToDouble(value, CultureInfo.InvariantCulture); return; }
                if (key == "planner" && !string.IsNullOrWhiteSpace(team.Planner) && (value as string ?? "").Trim() != team.Planner.Trim()
                    && string.IsNullOrWhiteSpace(team.PlannerParametersOf)) team.PlannerParametersOf = team.Planner.Trim();
                var before = SimuLean.Rules.ChoiceRules.NamedBy(team);
                team.Set(key, value);
                if (before.Count > 0) team.RuleParametersOf = SimuLean.Rules.ChoiceRules.Replaced(team.RuleParametersOf, before, SimuLean.Rules.ChoiceRules.NamedBy(team));
            }

            /// <summary>Extra members copy the last one (named team_n); at least one member.</summary>
            private void Resize(int n)
            {
                if (n < 1) throw new ArgumentException($"Team '{team.Name ?? team.Id}': {TeamMembers} = {n}: a team has at least 1 member.");
                if (team.Members.Count == 0) team.Members.Add(new ResourceMemberConfig { Name = (team.Name ?? team.Id) + "_1" });
                while (team.Members.Count > n) team.Members.RemoveAt(team.Members.Count - 1);
                while (team.Members.Count < n)
                {
                    var copy = ConfigCloner.DeepClone(team.Members[team.Members.Count - 1]);
                    copy.Name = NewMemberName(team);
                    team.Members.Add(copy);
                }
            }
        }

        /// <summary>A list's default order: <c>orderBy</c> (its text) and <c>descending</c>; its id, name and fields are
        /// structural.</summary>
        private sealed class ListBag : IConfigBag
        {
            private readonly ListConfig list;
            public ListBag(ListConfig list) { this.list = list; }

            public IEnumerable<(string key, object value)> Entries
            {
                get
                {
                    yield return ("orderBy", list.DefaultOrderBy ?? "");
                    yield return ("descending", list.DefaultDescending);
                }
            }

            public object Get(string key) => key == "orderBy" ? list.DefaultOrderBy ?? "" : key == "descending" ? (object)list.DefaultDescending : null;

            public void Set(string key, object value)
            {
                switch (key)
                {
                    case "orderBy": list.DefaultOrderBy = (Convert.ToString(value, CultureInfo.InvariantCulture) ?? "").Trim(); return;
                    case "descending": list.DefaultDescending = Convert.ToBoolean(value, CultureInfo.InvariantCulture); return;
                }
                throw new ArgumentException($"Parameter: a list has no setting '{key}' (orderBy, descending).");
            }
        }

        /// <summary>The transport network's keys (<see cref="NetworkOwner"/>: <c>segmentCapacity</c>, <c>nodeCapacity</c>), a
        /// node's (by id: <c>capacity</c>; its coordinates are the layout, structural) or a track's (by
        /// <see cref="TrackName"/>: <c>capacity</c>, <c>length</c>, <c>bidirectional</c>, <c>type</c>, <c>maxSpeed</c>; its ends and class
        /// structural) or a class of tracks' (by id: <c>maxSpeed</c>, <c>speedFactor</c>).</summary>
        private sealed class NetworkBag : IConfigBag
        {
            private readonly NetworkConfig net;
            private readonly NetworkNodeConfig node;
            private readonly NetworkTrackConfig track;
            private readonly NetworkZoneConfig zone;
            private readonly NetworkProfileConfig profile;

            public NetworkBag(NetworkConfig net, string owner)
            {
                this.net = net;
                if (owner == NetworkOwner) return;
                node = net.Nodes.Find(n => n != null && n.Id == owner);
                if (node != null) return;
                zone = net.Zones?.Find(z => z != null && z.Id == owner);
                if (zone != null) return;
                profile = net.Profiles?.Find(p => p != null && p.Id == owner);
                if (profile != null) return;
                var tracks = net.Tracks.FindAll(t => t != null && TrackName(t) == owner);
                if (tracks.Count > 1) throw new ArgumentException($"Parameter: {tracks.Count} tracks join '{owner}': the network's tracks between two nodes must be one.");
                track = tracks.Count == 1 ? tracks[0]
                    : throw new ArgumentException($"Parameter: the transport network has no node or track '{owner}' (its own keys: " +
                                                  $"network:{NetworkOwner}.<key>; a track: network:<From>-<To>.<key>)." +
                                                  NameSuggestions.DidYouMean(owner, net.Nodes.Where(n => n?.Id != null).Select(n => n.Id)
                                                                                     .Concat(net.Tracks.Where(t => t != null).Select(TrackName))
                                                                                     .Concat((net.Profiles ?? new List<NetworkProfileConfig>()).Where(p => p?.Id != null).Select(p => p.Id)).ToList()));
            }

            public IEnumerable<(string key, object value)> Entries
            {
                get
                {
                    if (node != null)
                    {
                        yield return ("capacity", node.Capacity);
                        yield return ("x", node.X); yield return ("y", node.Y); yield return ("z", node.Z);
                    }
                    else if (zone != null)
                    {
                        yield return ("capacity", zone.Capacity);
                        yield return ("nodes", zone.Nodes);
                    }
                    else if (profile != null)
                    {
                        yield return ("maxSpeed", profile.MaxSpeed);
                        yield return ("speedFactor", profile.SpeedFactor);
                    }
                    else if (track != null)
                    {
                        yield return ("capacity", track.Capacity);
                        yield return ("length", track.Length);
                        yield return ("bidirectional", track.Bidirectional);
                        yield return ("type", track.Type.ToString());
                        yield return ("maxSpeed", track.MaxSpeed);
                        yield return ("profile", track.Profile ?? "");
                    }
                    else
                    {
                        yield return ("segmentCapacity", net.SegmentCapacity);
                        yield return ("nodeCapacity", net.NodeCapacity);
                        yield return ("trafficPatience", net.TrafficPatience);
                    }
                }
            }

            public object Get(string key)
            {
                foreach (var (k, v) in Entries) if (k == key) return v;
                return null;
            }

            public void Set(string key, object value)
            {
                int Int(int least)
                {
                    int n = Convert.ToInt32(value, CultureInfo.InvariantCulture);
                    return n >= least ? n : throw new ArgumentException($"Parameter: the transport network's '{key}' = {n}: it is at least {least}.");
                }
                switch (key)
                {
                    case "maxSpeed" when profile != null: profile.MaxSpeed = Convert.ToDouble(value, CultureInfo.InvariantCulture); return;
                    case "speedFactor" when profile != null: profile.SpeedFactor = Convert.ToDouble(value, CultureInfo.InvariantCulture); return;
                    case "maxSpeed" when track != null: track.MaxSpeed = Convert.ToDouble(value, CultureInfo.InvariantCulture); return;
                    case "capacity" when node != null: node.Capacity = Int(0); return;
                    case "capacity" when zone != null: zone.Capacity = Int(1); return;
                    case "capacity" when track != null: track.Capacity = Int(0); return;
                    case "length" when track != null: track.Length = Convert.ToDouble(value, CultureInfo.InvariantCulture); return;
                    case "bidirectional" when track != null: track.Bidirectional = Convert.ToBoolean(value, CultureInfo.InvariantCulture); return;
                    case "type" when track != null:
                        track.Type = (SimuLean.Transport.TrackType)Enum.Parse(typeof(SimuLean.Transport.TrackType), Convert.ToString(value, CultureInfo.InvariantCulture), true);
                        return;
                    case "segmentCapacity" when node == null && track == null: net.SegmentCapacity = Int(1); return;
                    case "nodeCapacity" when node == null && track == null: net.NodeCapacity = Int(0); return;
                    case "trafficPatience" when node == null && track == null:
                        double patience = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                        net.TrafficPatience = patience >= 0 ? patience : throw new ArgumentException($"Parameter: the transport network's '{key}' = {patience}: it is at least 0.");
                        return;
                }
                throw new ArgumentException($"Parameter: the transport network has no setting '{key}' here.");
            }
        }
    }

    /// <summary>
    /// A decision variable bound to the model: applies the candidate's value to a copy of the config before it is built.
    /// </summary>
    public abstract class ModelParameter
    {
        public abstract DecisionVariable Variable { get; }

        /// <summary>Applies the value of variable <paramref name="index"/> of <paramref name="candidate"/> to <paramref name="config"/>.</summary>
        public abstract void Apply(SimulationConfig config, Candidate candidate, int index);

        /// <summary>Values that a search should try before others (what the model has now, simple rules); empty = none.</summary>
        public virtual IReadOnlyList<double[]> Starts => Array.Empty<double[]>();

        protected static ElementConfig ElementNamed(SimulationConfig config, string name)
        {
            return ModelParameterCatalog.ElementNamed(config, name, "Optimisation parameter");
        }
    }

    /// <summary>
    /// Any catalog parameter (<see cref="ModelParameterCatalog"/>) of an element, a resource team or a downtime: the
    /// candidate's value is written back the way the config stores it (<see cref="ValueEncoding"/>).
    /// </summary>
    public sealed class ConfigParameter : ModelParameter
    {
        public ParameterScope Scope { get; }
        /// <summary>The element / team name or the downtime id.</summary>
        public string Owner { get; }
        public ParameterInfo Info { get; }
        public override DecisionVariable Variable { get; }

        public ConfigParameter(ParameterScope scope, string owner, ParameterInfo info, double min, double max, string name = null)
        {
            Scope = scope; Owner = owner; Info = info ?? throw new ArgumentNullException(nameof(info));
            Variable = info.Variable(string.IsNullOrWhiteSpace(name) ? owner + "." + info.Key : name, min, max);
        }

        private static bool NamesPlanner(SimulationConfig model, string team)
            => model.ResourceTeams.Exists(t => (t.Name ?? t.Id) == team && t.Assignment == SimuLean.Resources.AssignmentMode.Batch && !string.IsNullOrWhiteSpace(t.Planner));

        /// <summary>The parameter <paramref name="key"/> of <paramref name="owner"/> in <paramref name="model"/> (its catalog
        /// entry), with the range [min, max] (null = the suggested one). Throws when the catalog does not offer it.</summary>
        public static ConfigParameter Of(SimulationConfig model, ParameterScope scope, string owner, string key,
                                         double? min = null, double? max = null, string name = null)
        {
            CheckPlace(model, scope, owner, key);
            var info = ModelParameterCatalog.Named(model, scope, owner, key) ?? DistributionKeys.TypeInfoOfAFormula(model, scope, owner, key);
            // a distribution key (transportBy.loadTime = "Constant~8") stands for its number when it has only one
            // (Rack.transportBy.loadTime, the key simulean_params lists, was "no parameter" — its catalog entry is
            // transportBy.loadTime.constantValue)
            // a distribution (a SamplerSettings): the numbers its chosen distribution uses
            List<ParameterInfo> parts = null;
            if (info == null && (scope == ParameterScope.Element || scope == ParameterScope.Downtime))
                parts = ModelParameterCatalog.For(model, scope, owner)
                    .Where(p => p.Key.StartsWith(key + ".", StringComparison.Ordinal) && p.Key.IndexOf('.', key.Length + 1) < 0
                                && p.Kind != VariableKind.Choice && p.Kind != VariableKind.Binary).ToList();
            if (parts != null && parts.Count == 1) info = parts[0];
            if (info == null)
            {
                // a name, a reference or a table: deliberately not a factor (the schema says so), not a typo
                var kind = scope == ParameterScope.Element ? ModelParameterCatalog.KindOf(model.Elements.Find(e => e.Name == owner), key)
                         : scope == ParameterScope.Network ? ParameterSchema.Network.Find(key)?.Rule.ToString().ToLowerInvariant() : null;
                if (kind == "structural")
                    throw new ArgumentException($"'{owner}.{key}' is structural (a name, a reference, a layout value): it cannot be a study " +
                                                "factor or an optimisation variable. Change it in the scene (simulean_set) and compare the runs.");
                if (parts != null && parts.Count > 1)
                    throw new ArgumentException($"'{owner}.{key}' is a distribution of {parts.Count} numbers: vary one of them, " +
                                                string.Join(", ", parts.Select(p => $"{p.Key} ({p.Label})")) + ".");
                if (ModelParameterCatalog.InactiveSamplerKey(model, scope, owner, key) is string used)
                    throw new ArgumentException($"'{key}' belongs to another distribution: '{owner}' uses {used}. Vary that distribution's keys, or the type too " +
                                                $"({key.Substring(0, key.LastIndexOf('.'))}.strategyType={used}|{DistributionKeys.TypesOf(key)[0]}).");
                if (ModelParameterCatalog.IsDistributionType(model, scope, owner, key))
                    throw new ArgumentException($"'{owner}' has no distribution in '{key.Substring(0, key.LastIndexOf('.'))}', so there is no type to vary. Give it one in the model first (Constant~1).");
                string hint = key == "transportBy.loadTime" || key == "transportBy.unloadTime"
                    ? " The element's carriers use their own load / unload times: vary the team's (team:<Team>.loadTime / unloadTime), " +
                      "or give the element its own (transportBy.overrideLoadTimes)."
                    : scope == ParameterScope.Team && key.StartsWith("plannerParameters.", StringComparison.Ordinal) && !NamesPlanner(model, owner)
                    ? " A planner's parameters are factors once the team of the model itself names it (assignment = Batch, longestWait, planner; the study may " +
                      "still compare it with none), or gives them a value in plannerParameters."
                    : ItemOfList(model, scope, owner, key)
                      ?? SimuLean.Serialization.NameSuggestions.DidYouMean(key, ModelParameterCatalog.ForAll(model, scope, owner).Select(p => p.Key));
                throw new ArgumentException($"'{owner}' has no parameter '{key}'." + hint);
            }
            if (info.IsText) throw new ArgumentException(TextSettingParameter.NeedsTexts(owner + "." + key, info.CurrentText));
            return new ConfigParameter(scope, owner, info, min ?? info.Min, max ?? info.Max, name);
        }

        // Works that go on from their progress have lost the tasks done and moved the others: a task by its place in the plan's list would be another one.
        internal static void CheckPlace(SimulationConfig model, ParameterScope scope, string owner, string key)
        {
            if (scope != ParameterScope.Element || key == null || !key.StartsWith("tasks[", StringComparison.Ordinal) || !model.StartedFrom.Exists(w => w.Station == owner)) return;
            throw new ArgumentException($"'{owner}.{key}': the works go on from their progress, so the places of '{owner}' in its list of tasks are not those of the plan. " +
                                        "Vary the task in the whole plan (progress=none, or In Use off), or change it in the model; the order (taskOrder) and the station's other settings can be varied.");
        }

        // a number of a list by its index (laneLengths[0]): the list is one parameter, varied whole; null when the key is not that
        private static string ItemOfList(SimulationConfig model, ParameterScope scope, string owner, string key)
        {
            var item = System.Text.RegularExpressions.Regex.Match(key ?? "", @"^(.+)\[(\d+)\]$");
            if (!item.Success) return null;
            string name = item.Groups[1].Value;
            var list = ModelParameterCatalog.Named(model, scope, owner, name);
            if (list == null || list.IsText || list.Kind == VariableKind.Choice || list.Kind == VariableKind.Binary || !(list.IsList || list.Length > 1)) return null;
            string[] now = (list.CurrentText ?? "").Trim('[', ']').Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToArray();
            string size = $" '{name}' is a list of {list.Length} number{(list.Length == 1 ? "" : "s")}, varied whole: each value gives all of them";
            if (now.Length > 6) return size + ".";   // too many to write out
            if (now.Length != list.Length || !int.TryParse(item.Groups[2].Value, out int i) || i >= now.Length
                || !double.TryParse(now[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                return size + (now.Length == list.Length ? $" (now {string.Join(",", now)})." : ".");
            var other = (string[])now.Clone();
            other[i] = (v == 0 ? 1 : v * 2).ToString("R", CultureInfo.InvariantCulture);
            string prefix = scope == ParameterScope.Element ? "" : scope.ToString().ToLowerInvariant() + ":";
            return $"{size}, e.g. {prefix}{owner}.{name}={string.Join(",", now)}|{string.Join(",", other)}.";
        }

        public override void Apply(SimulationConfig config, Candidate candidate, int index) => ApplyValues(config, candidate.Values(index));

        /// <summary>Writes one value given as text (a number, numbers separated by <c>,</c>, an option, true / false) — an
        /// <see cref="OptionsParameter"/>'s option.</summary>
        public void ApplyText(SimulationConfig config, string text) => ApplyValues(config, ParseText(text));

        /// <summary>A value given as text as the candidate values it stands for (checked: an option of a choice, numbers of
        /// the parameter's length).</summary>
        public double[] ParseText(string text)
        {
            text = (text ?? "").Trim();
            double[] v;
            if (Info.Kind == VariableKind.Choice)
            {
                int o = -1;
                for (int k = 0; k < Info.Options.Count; k++) if (string.Equals(Info.Options[k], text, StringComparison.OrdinalIgnoreCase)) o = k;
                if (o < 0) throw new FormatException($"'{Variable.Name}': '{text}' is not one of {string.Join(", ", Info.Options)}.");
                v = new double[] { o };
            }
            else if (Info.Kind == VariableKind.Binary && bool.TryParse(text, out bool b)) v = new double[] { b ? 1 : 0 };
            else
            {
                string[] parts = text.Trim('[', ']').Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
                v = new double[parts.Length];
                for (int k = 0; k < parts.Length; k++)
                    if (!double.TryParse(parts[k].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v[k]))
                        throw new FormatException($"'{Variable.Name}': '{parts[k].Trim()}' is not a number." + Study.RangeHint(parts[k]));
                if (v.Length != Info.Length)
                    throw new FormatException($"'{Variable.Name}': '{text}' has {v.Length} number(s), the parameter {Info.Length}.");
            }
            return v;
        }

        private void ApplyValues(SimulationConfig config, double[] v)
        {
            var bag = ModelParameterCatalog.Bag(config, Scope, Owner);
            string key = Info.ConfigKey ?? Info.Key;
            switch (Info.Encoding)
            {
                case ValueEncoding.Integer:
                    if (!Info.IsList) bag.Set(key, (int)v[0]);
                    else { var a = new int[v.Length]; for (int k = 0; k < a.Length; k++) a[k] = (int)v[k]; bag.Set(key, a); }
                    break;
                case ValueEncoding.Real:
                    bag.Set(key, Info.IsList ? (double[])v.Clone() : (object)v[0]);
                    break;
                case ValueEncoding.Bool: bag.Set(key, v[0] >= 0.5); break;
                case ValueEncoding.Choice: bag.Set(key, Info.Options[(int)v[0]]); break;
                case ValueEncoding.NumberList: bag.Set(key, string.Join("|", Texts(v))); break;
                case ValueEncoding.Members: bag.Set(key, (int)v[0]); break;
                case ValueEncoding.Property:
                {
                    string name = Info.Key.Substring(key.Length + 1);
                    var records = bag.Get(key) as List<PropertySettings>;
                    var rec = records?.Find(r => r != null && (r.Name ?? "").Trim() == name
                                                 && (r.Kind == PropertyValueKind.Number || r.Kind == PropertyValueKind.Numbers));
                    if (rec == null && (key == SimuLean.Rules.ChoiceRules.Key || Scope == ParameterScope.Team && key == "plannerParameters")
                        && records?.Find(r => r != null && (r.Name ?? "").Trim() == name) == null)
                    {
                        // the catalog offers a rule's or a planner's at its own value; the model has it from here on
                        if (records == null) bag.Set(key, records = new List<PropertySettings>());
                        records.Add(rec = PropertySettings.Number(name, v[0]));
                    }
                    if (rec == null) throw new ArgumentException($"'{Owner}' has no number property '{name}'.");
                    if (Info.Length == 1 && rec.Kind == PropertyValueKind.Number) rec.Value = v[0];
                    else { rec.Kind = PropertyValueKind.Numbers; rec.Numbers = (double[])v.Clone(); }
                    break;
                }
            }
        }

        private static string[] Texts(double[] v)
        {
            var s = new string[v.Length];
            for (int k = 0; k < s.Length; k++) s[k] = v[k].ToString("R", CultureInfo.InvariantCulture);
            return s;
        }
    }

    /// <summary>
    /// A catalog parameter searched over a given list of values only (<c>Buffer.capacity=2|4|8</c>,
    /// <c>Bed.properties.beds=1|2|3</c>): a <see cref="VariableKind.Choice"/> of the values as given, each written as the
    /// config stores the parameter (<see cref="ConfigParameter.ApplyText"/>). A numeric parameter given options is searched
    /// over those values only, never over the range between them.
    /// </summary>
    public sealed class OptionsParameter : ModelParameter
    {
        public ConfigParameter Parameter { get; }
        public override DecisionVariable Variable { get; }

        public OptionsParameter(ConfigParameter parameter, IEnumerable<string> options, string name = null)
        {
            Parameter = parameter ?? throw new ArgumentNullException(nameof(parameter));
            var list = new List<string>();
            foreach (string o in options ?? new string[0])
                if (!string.IsNullOrWhiteSpace(o) && !list.Contains(o.Trim())) list.Add(o.Trim());
            if (list.Count == 0) throw new ArgumentException($"'{parameter.Variable.Name}' needs at least one option.");
            Variable = DecisionVariable.Choice(name ?? parameter.Variable.Name, list);
            foreach (string o in list) Parameter.ParseText(o);   // each option is a valid value (throws otherwise)
        }

        public override void Apply(SimulationConfig config, Candidate candidate, int index)
            => Parameter.ApplyText(config, candidate.Option(index));
    }

    /// <summary>
    /// A declared text setting varied by its texts (<see cref="ModelParameterCatalog.IsTextSetting"/>): a resource use's
    /// priority expression (<c>Station.processBy.priority</c> = <c>prio</c> | <c>table('T', item.k, 'p')</c>), a team's
    /// request order written in place (<c>team:Ops.requestOrder</c> = <c>priority desc</c>), a reference. A
    /// <see cref="VariableKind.Choice"/> over the texts as given; <see cref="Apply"/> writes the chosen text, and the run's
    /// build checks it (an expression that does not parse, an order over an unknown field fail there). The catalog does not
    /// offer these keys — a study or an optimiser's options name them with their texts.
    /// </summary>
    public sealed class TextSettingParameter : ModelParameter
    {
        public ParameterScope Scope { get; }
        public string Owner { get; }
        public string Key { get; }
        public override DecisionVariable Variable { get; }

        public TextSettingParameter(ParameterScope scope, string owner, string key, IEnumerable<string> texts, string name = null)
        {
            Scope = scope; Owner = owner; Key = key;
            var list = new List<string>();
            foreach (string t in texts ?? new string[0])
            {
                string text = (t ?? "").Trim();   // a level is matched trimmed (Candidate.SetText)
                if (!list.Contains(text)) list.Add(text);
            }
            if (list.Count == 0) throw new ArgumentException($"'{name ?? owner + "." + key}' needs at least one text.");
            Variable = DecisionVariable.Choice(name ?? owner + "." + key, list);
        }

        public override void Apply(SimulationConfig config, Candidate candidate, int index)
            => ModelParameterCatalog.SetTextSetting(config, Scope, Owner, Key, candidate.Option(index));

        /// <summary>True when <paramref name="key"/> of <paramref name="owner"/> is varied by texts: a text setting the
        /// catalog lists as one (<see cref="ParameterInfo.IsText"/>) or does not list at all, not one it offers as a number
        /// (a constant priority) or a choice (a named order's name), which keep their kind.</summary>
        public static bool Applies(SimulationConfig model, ParameterScope scope, string owner, string key)
        {
            if (!ModelParameterCatalog.IsTextSetting(model, scope, owner, key)) return false;
            ConfigParameter.CheckPlace(model, scope, owner, key);
            foreach (var p in ModelParameterCatalog.ForAll(model, scope, owner)) if (p.Key == key) return p.IsText;
            return true;
        }

        /// <summary>The error for a text setting used without its texts.</summary>
        public static string NeedsTexts(string name, string current)
            => $"'{name}' is a text setting (now '{current}'): give the texts to try (a study's levels, an optimiser's options); " +
               "the numeric search does not vary it.";
    }

    /// <summary>
    /// The order of the rows of a schedule table (a source's arrivals table): the jobs are assigned to the existing time
    /// slots in the candidate's order — the <see cref="FixedColumns"/> (by default <c>Time</c>) keep their place, every
    /// other column moves with its row.
    /// </summary>
    public sealed class ScheduleSequenceParameter : ModelParameter
    {
        public string Element { get; }
        public ISet<string> FixedColumns { get; }
        public override DecisionVariable Variable { get; }

        public ScheduleSequenceParameter(string element, int rows, IEnumerable<string> fixedColumns = null, string name = null)
        {
            Element = element;
            FixedColumns = new HashSet<string>(fixedColumns ?? new[] { "Time" });
            Variable = DecisionVariable.Permutation(name ?? element + ".sequence", rows);
        }

        public override void Apply(SimulationConfig config, Candidate candidate, int index)
        {
            var e = ElementNamed(config, Element);
            var table = e.Get<Dictionary<string, List<string>>>("arrivalsTable")
                        ?? throw new ArgumentException($"Element '{Element}' has no schedule table.");
            int[] order = candidate.Vector(index);
            var result = new Dictionary<string, List<string>>();
            foreach (var kv in table)
            {
                if (kv.Value.Count != order.Length)
                    throw new ArgumentException($"Element '{Element}': the table has {kv.Value.Count} rows, the sequence {order.Length}.");
                if (FixedColumns.Contains(kv.Key)) { result[kv.Key] = new List<string>(kv.Value); continue; }
                var col = new List<string>(order.Length);
                foreach (int row in order) col.Add(kv.Value[row]);
                result[kv.Key] = col;
            }
            e.Set("arrivalsTable", result);
        }
    }

    /// <summary>
    /// The order in which the tasks of an assembly station take their turns (<c>Site.taskOrder</c>): a search looks for the best one,
    /// from the order that the station has now and from those that each <see cref="TaskRule"/> gives.
    /// </summary>
    public sealed class TaskOrderParameter : ModelParameter
    {
        public const string Key = "taskOrder";
        /// <summary>The level that asks for the search of an order.</summary>
        public const string Any = "*";
        public string Station { get; }
        public override DecisionVariable Variable { get; }
        public override IReadOnlyList<double[]> Starts { get; }

        public TaskOrderParameter(SimulationConfig model, string station, string name = null)
        {
            Station = station;
            var e = ElementNamed(model, station);
            var s = e.SettingsAs<AssemblyStationSettings>() ?? throw new ArgumentException($"'{station}' is not an assembly station: it has no tasks to order.");
            var tasks = AssemblyTaskTable.TasksOf(e, SimuLean.Data.DataResolver.Build(model)).Where(t => !string.IsNullOrWhiteSpace(t?.Id)).ToList();
            if (tasks.Count == 0) throw new ArgumentException($"Assembly station '{station}' has no tasks to order.");
            if (TaskTurns.Unnameable(tasks.Select(t => t.Id)) is string bad)
                throw new ArgumentException($"Assembly station '{station}': the task '{bad}' has '>' in its name, which separates the tasks of an order: give it another name.");
            Variable = DecisionVariable.Permutation(name ?? station + "." + Key, tasks.Select(t => t.Id.Trim()));
            var starts = new List<double[]>();
            void Start(TaskRule rule, string order)
            {
                var turns = AssemblyTaskTable.TurnsOf(tasks, rule, order, s.TaskTimeFactor);
                var row = Enumerable.Range(0, tasks.Count).OrderBy(i => turns?[i] ?? i).Select(i => (double)i).ToArray();
                if (!starts.Exists(x => x.SequenceEqual(row))) starts.Add(row);
            }
            Start(s.TaskRule, s.TaskOrder);
            foreach (TaskRule rule in Enum.GetValues(typeof(TaskRule))) Start(rule, null);
            Starts = starts;
        }

        public override void Apply(SimulationConfig config, Candidate candidate, int index)
            => ElementNamed(config, Station).Set(Key, candidate.Text(index));
    }

    /// <summary>One yes / no decision per row of a schedule table, written to a column (0 / 1) the model reads as a label.</summary>
    public sealed class ScheduleBinaryParameter : ModelParameter
    {
        public string Element { get; }
        public string Column { get; }
        public override DecisionVariable Variable { get; }

        public ScheduleBinaryParameter(string element, string column, int rows, string name = null)
        {
            Element = element; Column = column;
            Variable = DecisionVariable.Binary(name ?? element + "." + column, rows);
        }

        public override void Apply(SimulationConfig config, Candidate candidate, int index)
        {
            var e = ElementNamed(config, Element);
            var table = e.Get<Dictionary<string, List<string>>>("arrivalsTable")
                        ?? throw new ArgumentException($"Element '{Element}' has no schedule table.");
            int[] bits = candidate.Vector(index);
            var col = new List<string>(bits.Length);
            foreach (int bit in bits) col.Add(bit.ToString(CultureInfo.InvariantCulture));
            table[Column] = col;
        }
    }
}
