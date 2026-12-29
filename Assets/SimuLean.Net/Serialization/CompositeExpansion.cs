using System;
using System.Collections.Generic;

namespace SimuLean.Serialization
{
    /// <summary>
    /// An element type that is several elements when the model is built: one set of settings in the configuration (one owner
    /// for the catalog, a study and a runner file), its parts in the model and its results. Its handler adds the parts; the
    /// connections, downtimes and names that refer to it are moved to them (<see cref="CompositeExpansion"/>).
    /// </summary>
    public interface ICompositeHandler : IElementHandler
    {
        /// <summary>Adds the parts of <paramref name="element"/> and the connections between them to <paramref name="config"/>
        /// (the element itself is taken out by the caller) and says which part each connection of the element goes to.</summary>
        CompositeParts Expand(ElementConfig element, SimulationConfig config);
    }

    /// <summary>The parts of an expanded element that the rest of the model reaches.</summary>
    public sealed class CompositeParts
    {
        /// <summary>The id of the part that takes what is connected into the element.</summary>
        public string Input;
        /// <summary>The id of the part behind each output port, by port name (a <c>PortOutput</c> connection's <c>Port</c>).</summary>
        public readonly Dictionary<string, string> Outputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>The ids of the parts a downtime of the element stops.</summary>
        public readonly List<string> Stops = new List<string>();
        /// <summary>Called once every composite element is in its parts and all connections name them, with those of this element
        /// that left by a port: for a part that is not joined to the next element by a plain connection.</summary>
        public Action<SimulationConfig, List<(string port, ConnectionConfig connection)>> Connected;
        /// <summary>Called with the built elements, by id: for what the element tells about its own parts while they run (it reads,
        /// it changes nothing).</summary>
        public Action<IReadOnlyDictionary<string, Element>, SimClock> Built;
        /// <summary>The names of its ports for an error (every one, without the other spellings).</summary>
        public string PortHint = "";
    }

    /// <summary>Replaces the composite elements of a configuration by their parts (<see cref="ICompositeHandler"/>).</summary>
    public static class CompositeExpansion
    {
        /// <summary>The configuration a model is built from: <paramref name="config"/> itself when it has no composite element,
        /// else a copy with the parts of each in its place. <paramref name="registry"/> null = the engine's types.
        /// <paramref name="owners"/>, when given, receives the id of the composite element of each part, by the part's id;
        /// <paramref name="built"/> what each wants called once the model is built (<see cref="CompositeParts.Built"/>).</summary>
        public static SimulationConfig Expand(SimulationConfig config, ElementHandlerRegistry registry = null, IDictionary<string, string> owners = null,
                                              ICollection<Action<IReadOnlyDictionary<string, Element>, SimClock>> built = null)
        {
            if (config?.Elements == null || !HasComposite(config, ref registry)) return config;
            var c = config.Clone();
            var after = new List<Action>();
            for (int i = 0; i < c.Elements.Count; i++)
            {
                var element = c.Elements[i];
                if (element?.Type == null || !registry.TryGetHandler(element.Type, out var h) || !(h is ICompositeHandler composite)) continue;
                var rest = c.Elements.GetRange(i + 1, c.Elements.Count - i - 1);
                c.Elements.RemoveRange(i, c.Elements.Count - i);
                int first = c.Elements.Count;
                var own = new SimulationConfig();
                var parts = composite.Expand(element, own);
                var taken = new HashSet<string>(StringComparer.Ordinal);
                foreach (var e in c.Elements) Take(taken, e);
                foreach (var e in rest) Take(taken, e);
                foreach (var e in own.Elements)
                    if (taken.Contains(e.Id) || taken.Contains(e.Name))
                        throw new FormatException($"{element.Type} '{element.Name}': its part '{e.Name}' has the name of another element of the model; rename one.");
                c.Elements.AddRange(own.Elements);
                c.Elements.AddRange(rest);
                if (owners != null) foreach (var e in own.Elements) owners[e.Id] = element.Id;
                var left = Redirect(c, element, parts);
                c.Connections.AddRange(own.Connections);
                if (parts.Built != null) built?.Add(parts.Built);
                if (parts.Connected != null) after.Add(() => parts.Connected(c, left));
                i = first + own.Elements.Count - 1;
            }
            foreach (var connect in after) connect();
            return c;
        }

        /// <summary>The ids of the composite elements of <paramref name="config"/>.</summary>
        internal static HashSet<string> IdsIn(SimulationConfig config)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            ElementHandlerRegistry registry = null;
            if (!HasComposite(config, ref registry)) return ids;
            foreach (var e in config.Elements)
                if (e?.Id != null && e.Type != null && registry.TryGetHandler(e.Type, out var h) && h is ICompositeHandler) ids.Add(e.Id);
            return ids;
        }

        /// <summary>The names of the parts of the composite element <paramref name="element"/>.</summary>
        internal static HashSet<string> PartNames(ElementConfig element)
        {
            var own = new SimulationConfig();
            if (ElementHandlerRegistry.CreateDefault().TryGetHandler(element.Type, out var h) && h is ICompositeHandler composite) composite.Expand(element, own);
            return new HashSet<string>(own.Elements.ConvertAll(e => e.Name), StringComparer.Ordinal);
        }

        private static bool HasComposite(SimulationConfig config, ref ElementHandlerRegistry registry)
        {
            foreach (var e in config.Elements)
            {
                if (e?.Type == null) continue;
                registry = registry ?? ElementHandlerRegistry.CreateDefault();
                if (registry.TryGetHandler(e.Type, out var h) && h is ICompositeHandler) return true;
            }
            return false;
        }

        private static void Take(HashSet<string> taken, ElementConfig e)
        {
            if (e?.Id != null) taken.Add(e.Id);
            if (e?.Name != null) taken.Add(e.Name);
        }

        // what an element says of the ones that feed it (their order, which goes first) names the parts that do
        private static void RenameFeeder(ElementConfig e, ElementConfig composite, List<string> parts)
        {
            bool Is(string x) => x == composite.Id || x == composite.Name;
            var priority = e.Get<List<string>>("inputStrategy.priority", null);
            if (priority != null && priority.Exists(Is)) e.Set("inputStrategy.priority", In(priority, Is, parts));
            if (e.Settings is CombinerSettings combiner && combiner.InputOrder != null) combiner.InputOrder = In(combiner.InputOrder, Is, parts);
            if (e.Settings is TransferSettings transfer && transfer.Inputs != null)
            {
                int at = transfer.Inputs.FindIndex(Is);
                if (at < 0) return;
                // every part comes in where the composite did
                transfer.InputLegs = Repeat(transfer.InputLegs, at, parts.Count);
                transfer.InputHeadings = Repeat(transfer.InputHeadings, at, parts.Count);
                transfer.Inputs = In(transfer.Inputs, Is, parts);
            }
        }

        private static List<string> In(List<string> list, Predicate<string> isComposite, List<string> parts)
        {
            var result = new List<string>();
            foreach (string x in list) if (isComposite(x)) result.AddRange(parts); else result.Add(x);
            return result;
        }

        private static double[] Repeat(double[] values, int at, int times)
        {
            if (values == null || at >= values.Length) return values;
            var result = new List<double>(values);
            for (int i = 1; i < times; i++) result.Insert(at, values[at]);
            return result.ToArray();
        }

        // moves what refers to the element to its parts; gives the connections that left it, with their port
        private static List<(string port, ConnectionConfig connection)> Redirect(SimulationConfig c, ElementConfig element, CompositeParts parts)
        {
            string who = $"{element.Type} '{element.Name}'";
            var feeds = new Dictionary<string, List<string>>(StringComparer.Ordinal);   // the parts connected to each element
            var left = new List<(string, ConnectionConfig)>();
            foreach (var k in c.Connections)
            {
                string type = ConnectionConfig.EffectiveType(k);
                if (k.TargetId == element.Id)
                {
                    if (type != "General" && type != "PortOutput")
                        throw new FormatException($"{who}: a {type} connection cannot lead into it; connect an element before it.");
                    k.TargetId = parts.Input;
                }
                if (k.SourceId != element.Id) continue;
                if (type != "PortOutput" || !parts.Outputs.TryGetValue((k.Port ?? "").Trim(), out string part))
                    throw new FormatException($"{who}: the connection to '{k.TargetId}' " + (type == "PortOutput" ? $"names the port '{k.Port}'" : "names no port") +
                                              $"; connect it as a PortOutput with the port it leaves by ({parts.PortHint}).");
                left.Add((k.Port.Trim(), k));
                k.SourceId = part;
                if (k.TargetId != null)
                {
                    if (!feeds.TryGetValue(k.TargetId, out var fed)) feeds[k.TargetId] = fed = new List<string>();
                    if (!fed.Contains(part)) fed.Add(part);
                }
                k.ConnectionType = "General";
                k.Port = null;
            }
            foreach (var e in c.Elements) if (e?.Id != null && feeds.TryGetValue(e.Id, out var from)) RenameFeeder(e, element, from);
            foreach (var r in c.Reactions)
            {
                if (r == null) continue;
                string Refuse(string what) => $"Reaction '{r.Id}' {what} {who}, which is several elements in the model and gives no signal of its own";
                if (r.Sources != null && r.Sources.Exists(x => x == element.Id || x == element.Name))
                    throw new FormatException(Refuse("listens to") + ": listen to the element before it or after it (in a model file, to one of its parts: " +
                                              $"{string.Join(", ", parts.Stops)}).");
                if (r.Settings?.Actions != null && r.Settings.Actions.Exists(a => a?.Target != null && (a.Target == element.Id || a.Target == element.Name)))
                    throw new FormatException(Refuse("acts on") + ": stop it with a Timetable or a Shift on it, or act on the element before it or after it.");
            }
            foreach (var d in c.Downtimes)
            {
                int at = d?.TargetIds?.IndexOf(element.Id) ?? -1;
                if (at < 0) continue;
                // each part gets a generator of its own: only stops at given times fall on all of them together
                if ((d.Kind != "Timetable" && d.Kind != "Shift") || !string.IsNullOrEmpty(d.Settings?.DataTable) 
                    || d.Settings?.RepairBy != null && ResourceBuild.IsActive(d.Settings.RepairBy.Team, d.Settings.RepairBy.Requirements))
                    throw new FormatException($"Downtime '{d.Id}': it stops the {who}, whose {parts.Stops.Count} parts stop together only at given times: use a " +
                                              "Timetable with its rows in the model or a Shift, without a repair crew (random failures would stop each part on its own).");
                if (d.Settings?.Rows != null)
                    for (int r = d.Settings.Rows.Count - 1; r >= 0; r--)
                    {
                        var row = d.Settings.Rows[r];
                        if (row?.Target != element.Id) continue;
                        d.Settings.Rows.RemoveAt(r);
                        d.Settings.Rows.InsertRange(r, parts.Stops.ConvertAll(id =>
                        {
                            var own = ConfigCloner.DeepClone(row);
                            own.Target = id;
                            return own;
                        }));
                    }
                d.TargetIds.RemoveAt(at);
                d.TargetIds.InsertRange(at, parts.Stops);
            }
            return left;
        }
    }
}
