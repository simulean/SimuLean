using System;
using System.Collections.Generic;

namespace SimuLean.Optimization
{
    /// <summary>
    /// What the keys of a config mean for parameterisation — declared once per element type (its handler's
    /// <see cref="SimuLean.Serialization.IElementHandler.Schema"/>), for resource teams and for downtimes. Numbers, bools
    /// and number arrays need no declaration (their type says it); a text or a list must be declared: an option
    /// (<see cref="Choice"/>), a sampler spec <c>Type~p1~p2</c> (<see cref="Sampler"/>), numbers in a text
    /// <c>a|b|c</c> (<see cref="NumberList"/>), a list of numbers (<see cref="Numbers"/>), an expression that is a number
    /// while constant (<see cref="Expression"/>) — or <see cref="Structural"/> (names, references, tables, other
    /// expressions: not a parameter). A key left undecided fails the catalog test, so a new
    /// element type, key or property is offered — or deliberately not — from the start.
    /// </summary>
    public sealed class ParameterSchema : SimuLean.Serialization.ISettingsSchema
    {
        internal enum Rule { Structural, Choice, NumberList, Properties, File, Expression, MachineName, Order }

        internal sealed class Entry
        {
            public Rule Rule;
            public string[] Options;
            /// <summary><see cref="ChoiceFrom"/>: the key whose <c>name=…</c> records give the options.</summary>
            public string OptionsKey;
            public bool Integer;
        }

        internal sealed class Refinement
        {
            public string Label;
            public double? Min, Max;
        }

        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly Dictionary<string, Refinement> refinements = new Dictionary<string, Refinement>(StringComparer.Ordinal);
        // keys offered only while their LogicWhen holds (the condition and the group type its siblings belong to), and keys
        // that index the element's outputs (SettingAttribute.OfferOnlyWhen / OutputIndex)
        private readonly Dictionary<string, (string when, Type group)> offeredWhen = new Dictionary<string, (string, Type)>(StringComparer.Ordinal);
        private readonly HashSet<string> outputIndexes = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Not parameters: names, references, labels, tables, expressions, coordinates…</summary>
        public ParameterSchema Structural(params string[] keys)
        {
            foreach (var k in keys) entries[k] = new Entry { Rule = Rule.Structural };
            return this;
        }

        /// <summary>A data file (e.g. a schedule source's table): varied by a study / experiment with
        /// file names as its levels (<c>Owner.key=A.csv|B.csv</c>, read when each run's config is built); not offered to the
        /// numeric optimisers (no option set of its own).</summary>
        public ParameterSchema File(params string[] keys)
        {
            foreach (var k in keys) entries[k] = new Entry { Rule = Rule.File };
            return this;
        }

        /// <summary>A text that names one of the alternatives listed in another key of the same config: the
        /// records of <paramref name="optionsKey"/> are <c>name=definition</c> (e.g. a team's named request orders,
        /// <c>R2=|distance</c>), and the options are their names. A value that is not one of the names (a definition
        /// written in place) is not offered, as for <see cref="Choice(string, string[])"/>.</summary>
        public ParameterSchema ChoiceFrom(string key, string optionsKey)
        {
            entries[key] = new Entry { Rule = Rule.Choice, OptionsKey = optionsKey };
            return this;
        }

        /// <summary>The names of records: typed records with a <c>name</c> setting (a team's <c>namedOrders</c>), or
        /// <c>name=definition</c> texts (a list, or one text with records separated by new lines / <c>;</c>); in order,
        /// without duplicates.</summary>
        public static string[] RecordNames(object records)
        {
            var names = new List<string>();
            if (records is System.Collections.IList typed && !(records is IEnumerable<string>))
            {
                foreach (object r in typed)
                {
                    var m = r == null ? null : SimuLean.Serialization.SettingsPaths.Find(r.GetType(), "name");
                    string n = (m?.Get(r) as string)?.Trim();
                    if (!string.IsNullOrEmpty(n) && !names.Contains(n)) names.Add(n);
                }
                return names.ToArray();
            }
            IEnumerable<string> list = records as IEnumerable<string>;
            if (list == null && records is string text) list = text.Split(new[] { (char)10, ';' }, StringSplitOptions.RemoveEmptyEntries);
            if (list != null)
                foreach (string r in list)
                {
                    int eq = r?.IndexOf('=') ?? -1;
                    if (eq <= 0) continue;
                    string n = r.Substring(0, eq).Trim();
                    if (n.Length > 0 && !names.Contains(n)) names.Add(n);
                }
            return names.ToArray();
        }

        /// <summary>A text that is one of <paramref name="options"/>.</summary>
        public ParameterSchema Choice(string key, params string[] options)
        {
            entries[key] = new Entry { Rule = Rule.Choice, Options = options };
            return this;
        }

        /// <summary>A text that is the name of a value of <typeparamref name="T"/>.</summary>
        public ParameterSchema Choice<T>(string key) where T : struct, Enum => Choice(key, Enum.GetNames(typeof(T)));

        void SimuLean.Serialization.ISettingsSchema.Choice<T>(string key) => Choice<T>(key);

        /// <summary>A text of numbers separated by <c>|</c> (e.g. <c>"1|1|0.5"</c>): one vector parameter.</summary>
        public ParameterSchema NumberList(string key, bool integer = false)
        {
            entries[key] = new Entry { Rule = Rule.NumberList, Integer = integer };
            return this;
        }

        /// <summary>An expression (e.g. a resource use's priority): a number parameter while it is a constant
        /// (<c>"5"</c>; a study's level writes the number as the expression's text), not offered while it reads the item or
        /// the model (<c>"item.prio"</c> — change it in the scene).</summary>
        public ParameterSchema Expression(params string[] keys)
        {
            foreach (var k in keys) entries[k] = new Entry { Rule = Rule.Expression };
            return this;
        }

        /// <summary>The name of something the machine that runs the model has (a planner): varied by the texts a study or an
        /// optimiser is given, never by a list of its own — what this machine has says nothing of the one that runs it.</summary>
        public ParameterSchema MachineName(string key)
        {
            entries[key] = new Entry { Rule = Rule.MachineName };
            return this;
        }

        /// <summary>The owner's records by name, in an order: varied by the orders given, or a search looks for the best one
        /// (<see cref="TaskOrderParameter"/>).</summary>
        public ParameterSchema Order(string key)
        {
            entries[key] = new Entry { Rule = Rule.Order };
            return this;
        }

        /// <summary>User properties (<see cref="SimuLean.Serialization.PropertySettings"/> records): each number / number
        /// array is a parameter <c>key.name</c>; texts and references are not.</summary>
        public ParameterSchema Properties(string key)
        {
            entries[key] = new Entry { Rule = Rule.Properties };
            return this;
        }

        private static readonly Dictionary<Type, ParameterSchema> generated = new Dictionary<Type, ParameterSchema>();

        /// <summary>
        /// The schema of a settings class (the catalog by reflection): every declared setting's role from its
        /// <see cref="SimuLean.Serialization.SettingAttribute"/> (an enum by its names), its label and range; then the type's
        /// own refinements (<see cref="SimuLean.Serialization.ElementSettings.Refine"/>). Cached per type.
        /// </summary>
        public static ParameterSchema Of(Type settingsType)
        {
            lock (generated)
            {
                if (generated.TryGetValue(settingsType, out var cached)) return cached;
                var s = new ParameterSchema();
                // a list of records declared as user properties: its numbers are parameters by the record's name
                foreach (var m in SimuLean.Serialization.SettingsPaths.Members(settingsType))
                {
                    var la = (SimuLean.Serialization.SettingAttribute)Attribute.GetCustomAttribute(m.Field, typeof(SimuLean.Serialization.SettingAttribute));
                    if (la?.Role == SimuLean.Serialization.SettingRole.Properties) s.Properties(m.Key);
                }
                foreach (var (path, m) in SimuLean.Serialization.SettingsPaths.DeclaredMembers(settingsType))
                {
                    var a = (SimuLean.Serialization.SettingAttribute)Attribute.GetCustomAttribute(m.Field, typeof(SimuLean.Serialization.SettingAttribute));
                    Type u = Nullable.GetUnderlyingType(m.Type) ?? m.Type;
                    var role = a?.Role ?? SimuLean.Serialization.SettingRole.Auto;
                    switch (role)
                    {
                        case SimuLean.Serialization.SettingRole.Structural: s.Structural(path); break;
                        case SimuLean.Serialization.SettingRole.Choice:
                            s.Choice(path, a.Choices ?? Enum.GetNames(a.Options ?? u)); break;
                        case SimuLean.Serialization.SettingRole.ChoiceFrom: s.ChoiceFrom(path, a.OptionsFrom); break;
                        case SimuLean.Serialization.SettingRole.SamplerType: s.Choice(path, SamplerTypes); break;
                        case SimuLean.Serialization.SettingRole.NumberList: s.NumberList(path, a.Integer); break;
                        case SimuLean.Serialization.SettingRole.File: s.File(path); break;
                        case SimuLean.Serialization.SettingRole.Expression: s.Expression(path); break;
                        case SimuLean.Serialization.SettingRole.Rule:
                            s.Choice(path, SimuLean.Rules.ChoiceRules.Names(a.RuleKind != null ? SimuLean.Rules.ChoiceRules.SiteOfKey(a.RuleKind)
                                                                                                : SimuLean.Rules.ChoiceRules.SiteOf(a.Logic)));
                            break;
                        case SimuLean.Serialization.SettingRole.MachineName: s.MachineName(path); break;
                        case SimuLean.Serialization.SettingRole.Order: s.Order(path); break;
                        default: if (u.IsEnum) s.Choice(path, Enum.GetNames(u)); break;
                    }
                    if (a != null && (a.Label != null || !double.IsNaN(a.Min) || !double.IsNaN(a.Max)))
                        s.Describe(path, a.Label, double.IsNaN(a.Min) ? (double?)null : a.Min, double.IsNaN(a.Max) ? (double?)null : a.Max);
                    if (a != null && a.OfferOnlyWhen && a.LogicWhen != null) s.offeredWhen[path] = (a.LogicWhen, m.Field.DeclaringType);
                    if (a != null && a.OutputIndex) s.outputIndexes.Add(path);
                }
                if (typeof(SimuLean.Serialization.ElementSettings).IsAssignableFrom(settingsType) && !settingsType.IsAbstract)
                    ((SimuLean.Serialization.ElementSettings)Activator.CreateInstance(settingsType)).Refine(s);
                generated[settingsType] = s;
                return s;
            }
        }

        /// <summary>The declared settings of a settings class that no role decides: a text or a list left as
        /// <see cref="SimuLean.Serialization.SettingRole.Auto"/> (each must become a parameter or be declared).</summary>
        public static List<string> Undecided(Type settingsType)
        {
            var list = new List<string>();
            var schema = Of(settingsType);
            foreach (var (path, m) in SimuLean.Serialization.SettingsPaths.DeclaredMembers(settingsType))
            {
                Type u = Nullable.GetUnderlyingType(m.Type) ?? m.Type;
                bool byType = u.IsPrimitive || u.IsEnum || (u.IsArray && u.GetElementType().IsPrimitive);
                if (!byType && schema.Find(path) == null) list.Add(path);
            }
            return list;
        }

        /// <summary>A better label and / or range bounds for a parameter (all optional).</summary>
        public ParameterSchema Describe(string key, string label = null, double? min = null, double? max = null)
        {
            refinements[key] = new Refinement { Label = label, Min = min, Max = max };
            return this;
        }

        /// <summary>A new schema with the declarations of both (this one's win).</summary>
        public ParameterSchema With(ParameterSchema other)
        {
            var s = new ParameterSchema();
            foreach (var src in new[] { other, this })
            {
                if (src == null) continue;
                foreach (var kv in src.entries) s.entries[kv.Key] = kv.Value;
                foreach (var kv in src.refinements) s.refinements[kv.Key] = kv.Value;
                foreach (var kv in src.offeredWhen) s.offeredWhen[kv.Key] = kv.Value;
                s.outputIndexes.UnionWith(src.outputIndexes);
            }
            return s;
        }

        /// <summary>The condition under which <paramref name="key"/> is offered (its <c>LogicWhen</c>, and the group type its
        /// siblings belong to), or null when it is always offered.</summary>
        internal (string when, Type group)? OfferedWhen(string key)
            => offeredWhen.TryGetValue(key, out var w) || offeredWhen.TryGetValue(Pattern(key), out w) ? w : ((string, Type)?)null;

        /// <summary>True when <paramref name="key"/> is the index of one of the element's outputs.</summary>
        internal bool IsOutputIndex(string key) => outputIndexes.Contains(key) || outputIndexes.Contains(Pattern(key));

        /// <summary>The entry declared under exactly this key (no pattern), or null.</summary>
        internal Entry Declared(string key) => entries.TryGetValue(key, out var e) ? e : null;

        internal Entry Find(string key) => entries.TryGetValue(key, out var e) || entries.TryGetValue(Pattern(key), out e) ? e : null;

        /// <summary>A path with its list indexes removed (<c>tasks[2].duration</c> → <c>tasks[].duration</c>): how a schema
        /// declares the settings of a list of records once for every record.</summary>
        public static string Pattern(string key)
        {
            // read by hand, not by a Regex: every key of an element asks for it several times each time a factor is
            // resolved, and a source with a rate table has thousands of keys
            if (key == null) return "";
            int open = key.IndexOf('[');
            if (open < 0) return key;
            var sb = new System.Text.StringBuilder(key.Length);
            int from = 0;   // what is not copied yet
            while (open >= 0)
            {
                int end = open + 1;
                while (end < key.Length && char.IsDigit(key[end])) end++;
                if (end > open + 1 && end < key.Length && key[end] == ']')
                {
                    sb.Append(key, from, open + 1 - from);
                    from = end;
                }
                open = key.IndexOf('[', open + 1);
            }
            return from == 0 ? key : sb.Append(key, from, key.Length - from).ToString();
        }

        /// <summary>Every key the schema decides, in declaration order: its rule (<c>structural</c>, <c>choice</c>,
        /// <c>sampler</c>, <c>numberList</c>, <c>numbers</c>, <c>properties</c>, <c>file</c>, or <c>number</c> for a key
        /// only described — offered by its type) and a choice's options (or the key listing them).</summary>
        public IEnumerable<(string key, string rule, string[] options, string label)> Declarations
        {
            get
            {
                foreach (var kv in entries)
                {
                    string rule = kv.Value.Rule.ToString();
                    rule = char.ToLowerInvariant(rule[0]) + rule.Substring(1);
                    string[] options = kv.Value.Options ?? (kv.Value.OptionsKey != null ? new[] { "(the names in " + kv.Value.OptionsKey + ")" } : null);
                    yield return (kv.Key, rule, options, Refine(kv.Key)?.Label);
                }
                foreach (var kv in refinements)
                    if (!entries.ContainsKey(kv.Key)) yield return (kv.Key, "number", null, kv.Value.Label);
            }
        }
        /// <summary>Every declared key with its entry (the catalog's text settings left unset).</summary>
        internal IEnumerable<KeyValuePair<string, Entry>> Entries => entries;

        internal Refinement Refine(string key) => refinements.TryGetValue(key, out var r) || refinements.TryGetValue(Pattern(key), out r) ? r : null;

        // ── the shared schemas ─────────────────────────────────────────────

        /// <summary>Distribution names of the flat sampler keys (<c>delayStrategy.strategyType</c>…; see the build helpers).</summary>
        public static readonly string[] SamplerTypes =
        {
            "Constant", "Uniform", "Normal", "Exponential", "ExponentialMean", "Triangular", "Gamma", "Weibull", "LogNormal", "Beta",
            "ChiSquare", "StudentT", "FDistribution", "Poisson", "Binomial", "DiscreteUniform", "Discrete",
        };

        /// <summary>The settings every element may have (routing, admission, resources, location…): the schema of
        /// <see cref="SimuLean.Serialization.ElementSettings"/> (each type's is <see cref="Of"/> its settings class).</summary>
        public static ParameterSchema Common => Of(typeof(SimuLean.Serialization.ElementSettings));

        private static ParameterSchema team;

        /// <summary>The parameters of a resource team: the schema of <see cref="SimuLean.Serialization.ResourceTeamConfig"/>
        /// (its typed settings) and the catalog's <c>members</c> (the number of members).</summary>
        public static ParameterSchema Team
            => team ?? (team = Of(typeof(SimuLean.Serialization.ResourceTeamConfig))
                                   .With(new ParameterSchema().Describe(ModelParameterCatalog.TeamMembers, "Members", min: 1)));

        /// <summary>The parameters of a downtime: the schema of <see cref="SimuLean.Serialization.DowntimeSettings"/> (every kind).</summary>
        public static ParameterSchema Downtime => Of(typeof(SimuLean.Serialization.DowntimeSettings));

        /// <summary>The parameters of a reaction: the schema of <see cref="SimuLean.Serialization.ReactionSettings"/> —
        /// <c>reactionEnabled</c>, the time signals' times and, per action, its value while a plain number
        /// (<c>actions[i].value</c>), its stop duration and its number of members; expressions, names and references are
        /// structural.</summary>
        public static ParameterSchema Reaction => Of(typeof(SimuLean.Serialization.ReactionSettings));

        private static ParameterSchema list;

        /// <summary>The parameters of a list (<see cref="SimuLean.Serialization.ListConfig"/>, the <c>list:</c> scope): its
        /// default order, a field or expression (<c>orderBy</c>; empty = push order) and its direction.</summary>
        public static ParameterSchema List
            => list ?? (list = new ParameterSchema()
                   .Expression("orderBy")
                   .Describe("orderBy", "Default order: a field or expression (empty = push order, first in first out; pushTime descending = last in first out)")
                   .Describe("descending", "The default order descending"));

        private static ParameterSchema network;

        /// <summary>The parameters of the transport network (<see cref="SimuLean.Serialization.NetworkConfig"/>, the
        /// <c>network:</c> scope): the network's track and node capacities, a node's capacity, a track's capacity, length,
        /// direction, type and speed limit, a class of tracks' limit and factor; a node's coordinates are the layout and a
        /// track's class what it is (structural: changed in the scene).</summary>
        public static ParameterSchema Network
            => network ?? (network = new ParameterSchema()
                   .Structural("x", "y", "z", "nodes", "profile")
                   .Choice<SimuLean.Transport.TrackType>("type")
                   .Describe("segmentCapacity", "Vehicles a track holds at once (traffic)", min: 1)
                   .Describe("nodeCapacity", "Vehicles on a node at once (traffic; 0 = nodes not reserved)", min: 0)
                   .Describe("trafficPatience", "How long a vehicle standing with no end in sight is waited for (traffic, avoiding teams; 0 = for good)", min: 0)
                   .Describe("capacity", "Vehicles at once (traffic; 0 = the network's)", min: 0)
                   .Describe("length", "Track length (< 0 = the straight distance)")
                   .Describe("maxSpeed", "The highest speed on the track, or on the tracks of the class (m/s; 0 = a track: its class's; a class: no limit)", min: 0)
                   .Describe("speedFactor", "Multiplies the speed limits of the tracks of the class (0.8 = a fifth slower)", min: 0));
    }
}
