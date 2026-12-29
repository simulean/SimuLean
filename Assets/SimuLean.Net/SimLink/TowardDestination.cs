using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using SimuLean.Transport;

namespace SimuLean
{
    /// <summary>
    /// An element that carries items over a distance, for destination routing (<see cref="TowardDestinationStrategy"/>):
    /// how far an item travels inside it between the hand-over from one neighbour and the hand-over to another. An
    /// element that does not implement it counts as 0 m (a station, a gate, a buffer). The answer may depend on the pair
    /// (a junction whose legs differ per input and output).
    /// </summary>
    public interface IRouteLength
    {
        /// <summary>The distance in metres from the hand-over by <paramref name="from"/> to the hand-over to
        /// <paramref name="to"/>: <paramref name="from"/> is the element that sends to this one (as its link names it),
        /// <paramref name="to"/> the destination this one's link sends to (a port when the destination resolves one).
        /// Finite and ≥ 0.</summary>
        double RouteLength(Element from, Element to);
    }

    /// <summary>
    /// The connections of one model as a route graph, for destination routing: built once per model from every element's
    /// output link (connections, carried and walked destinations, milk-run flows), then searched with the
    /// <see cref="TransportNetwork"/>'s deterministic Dijkstra. A node is a <b>hand-over</b> (an element sending to the
    /// next), so a distance can depend on how an item enters and leaves an element (<see cref="IRouteLength"/>); the tracks
    /// run backwards, from each element to the hand-overs into it, so one search per destination settles the distance to it
    /// from every hand-over of the model. Besides the distance, each hand-over gets the fewest hand-overs left on a shortest
    /// route (the tie-break between routes of the same length, so an item never circles through elements of no length). The
    /// connections are read when the graph is built (at the end of the model's build, or at the first routing decision of a
    /// model written in code) and must not change during the run. Read-only: it moves no item and draws no number.
    /// <para>What it does not see: a hand-over that is not an output link — an element giving its own items to its outbound
    /// port (a separator's or a picking face's empties) is taken as passing every item it receives to that port at no
    /// distance, a port that issues new items (a call-off's orders, copies, initial stock) passes nothing on, and a list
    /// (push / pull) ends a route.</para>
    /// </summary>
    public sealed class DestinationRoutes
    {
        private static readonly ConditionalWeakTable<SimContext, DestinationRoutes> ofModel = new ConditionalWeakTable<SimContext, DestinationRoutes>();
        private static readonly TrackType[] RouteTracks = { TrackType.Conveyor };
        private static readonly IReadOnlyList<Element> None = new Element[0];

        private readonly SimContext model;
        private readonly TransportNetwork network = new TransportNetwork();
        // the nodes (hand-overs and targets) by index, and the tracks out of each, as laid in the network (backwards)
        private readonly List<string> ids = new List<string>();
        private readonly List<List<(int to, double length)>> tracks = new List<List<(int to, double length)>>();
        // a hand-over (sender, receiver) → its node; an element → the node its distances are searched from
        private readonly Dictionary<(Element, Element), int> handOver = new Dictionary<(Element, Element), int>();
        private readonly Dictionary<Element, int> target = new Dictionary<Element, int>();
        private readonly Dictionary<Element, IReadOnlyList<Element>> outputsOf = new Dictionary<Element, IReadOnlyList<Element>>();
        // per destination: the distance and the hand-overs left from every node (searched at the first ask)
        private readonly Dictionary<Element, (double[] distance, int[] hops)> toward = new Dictionary<Element, (double[], int[])>();
        // destination names resolved so far (the elements do not change after the build; a routing decision then looks up
        // its label's value without the model's lock)
        private readonly Dictionary<string, Element> byName = new Dictionary<string, Element>(StringComparer.Ordinal);

        /// <summary>The route graph of <paramref name="model"/>, built at the first call for that model.</summary>
        public static DestinationRoutes Of(SimContext model)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            return ofModel.GetValue(model, m => new DestinationRoutes(m));
        }

        /// <summary>Builds the route graph of <paramref name="model"/> from its connections now (its build is complete),
        /// replacing one built before from fewer connections.</summary>
        public static DestinationRoutes Build(SimContext model)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            var routes = new DestinationRoutes(model);
            lock (ofModel)
            {
                ofModel.Remove(model);
                ofModel.Add(model, routes);
            }
            return routes;
        }

        private DestinationRoutes(SimContext model)
        {
            this.model = model;
            var elements = model.Elements;
            var into = new Dictionary<Element, List<Element>>();   // each element's senders, in the order met
            foreach (var e in elements)
            {
                var outs = DestinationsOf(e);
                outputsOf[e] = outs;
                foreach (var o in outs)
                {
                    if (o == null || handOver.ContainsKey((e, o))) continue;
                    handOver[(e, o)] = Node("h");
                    if (!into.TryGetValue(o, out var senders)) into[o] = senders = new List<Element>();
                    senders.Add(e);
                }
            }
            foreach (var e in elements) target[e] = Node("t");
            // through each element: from every hand-over out of it back to every hand-over into it
            foreach (var v in elements)
            {
                if (!into.TryGetValue(v, out var senders)) continue;
                var router = v as IRouteLength;
                foreach (var w in outputsOf[v])
                {
                    if (w == null) continue;
                    int outNode = handOver[(v, w)];
                    foreach (var u in senders)
                    {
                        int inNode = handOver[(u, v)];
                        if (inNode == outNode) continue;   // an element connected to itself: the loop shortens no route
                        double length = router != null ? router.RouteLength(u, w) : 0;
                        if (double.IsNaN(length) || double.IsInfinity(length) || length < 0)
                            throw new InvalidOperationException($"Element '{v.Name}': its route length from '{u.Name}' to '{w.Name}' is {length}; it must be a finite number ≥ 0.");
                        Track(outNode, inNode, length);
                    }
                }
                // an outbound port that hands over the element's own items (its private hand-over is no link): what enters the
                // element may leave there; a port that issues new items (orders, copies, initial stock) passes nothing on
                if (v is IPortedElement ported)
                    foreach (var p in ported.Ports)
                    {
                        if (!(p.Value is OutboundPort port) || port == v || port.Generates || !outputsOf.TryGetValue(port, out var portOuts)) continue;
                        foreach (var w in portOuts)
                            if (w != null)
                                foreach (var u in senders) Track(handOver[(port, w)], handOver[(u, v)], 0);
                    }
            }
            // each element's target: the hand-overs into it, into its ports and into its entry ports, at no distance
            foreach (var d in elements)
            {
                var linked = new HashSet<Element>();
                Link(target[d], d, into, linked);
                if (d is IPortedElement ported)
                    foreach (var p in ported.Ports) Link(target[d], p.Value, into, linked);
                foreach (var p in d.EntryPorts) Link(target[d], p, into, linked);   // a combiner's component inputs
            }
        }

        private int Node(string prefix)
        {
            string id = prefix + ids.Count.ToString(CultureInfo.InvariantCulture);
            network.AddNode(id, 0, 0, 0);
            ids.Add(id);
            tracks.Add(new List<(int, double)>());
            return ids.Count - 1;
        }

        private void Track(int from, int to, double length)
        {
            network.AddTrack(ids[from], ids[to], length, bidirectional: false, type: TrackType.Conveyor);
            tracks[from].Add((to, length));
        }

        private void Link(int targetNode, Element receiver, Dictionary<Element, List<Element>> into, HashSet<Element> linked)
        {
            if (receiver == null || !linked.Add(receiver) || !into.TryGetValue(receiver, out var senders)) return;
            foreach (var u in senders) Track(targetNode, handOver[(u, receiver)], 0);
        }

        /// <summary>The elements <paramref name="e"/>'s output link hands items to, in connection order (none: no output, or
        /// a list). A milk-run origin: its flows' destinations in flow order, then where its empties go.</summary>
        public static IReadOnlyList<Element> DestinationsOf(Element e)
        {
            var output = e?.GetOutput();
            if (output is GeneralLink g) return g.Outputs;
            if (output is Resources.ResourceTransportLink t) return t.Destinations;
            if (output is WalkLink w) return w.Destinations;
            if (output is Resources.MilkRun run)
            {
                var list = new List<Element>();
                foreach (var f in run.Flows) if (f.Origin == e && !list.Contains(f.Destination)) list.Add(f.Destination);
                foreach (var s in run.Stops)
                {
                    var d = s.EmptiesDestination ?? run.EmptiesDestination;
                    if (d != null && s.EmptiesOrigins.Contains(e) && !list.Contains(d)) list.Add(d);
                }
                return list;
            }
            return None;
        }

        /// <summary>The outputs of <paramref name="e"/> when the graph was built, in connection order.</summary>
        public IReadOnlyList<Element> OutputsOf(Element e) => e != null && outputsOf.TryGetValue(e, out var o) ? o : None;

        /// <summary>The element a destination label names (an element's name, or a port's <c>Owner.Port</c>), or null.
        /// Names resolve as <see cref="SimContext.FindElement"/> does (one model per clock).</summary>
        public Element Find(string destination)
        {
            if (string.IsNullOrEmpty(destination)) return null;
            if (!byName.TryGetValue(destination, out var e)) byName[destination] = e = model.FindElement(destination);
            return e;
        }

        /// <summary>The shortest distance in metres from the hand-over <paramref name="from"/> → <paramref name="output"/> to
        /// <paramref name="destination"/> (0 when <paramref name="output"/> is the destination or one of its ports), or
        /// +∞ when no chain of connections leads there.</summary>
        public double Distance(Element from, Element output, Element destination) => Measure(from, output, destination, out _);

        /// <summary>As <see cref="Distance"/>, with the fewest hand-overs left on a route of that length
        /// (<paramref name="hops"/>: 1 when <paramref name="output"/> is the destination; <see cref="int.MaxValue"/> when
        /// unreachable).</summary>
        public double Measure(Element from, Element output, Element destination, out int hops)
        {
            hops = int.MaxValue;
            if (destination == null || !handOver.TryGetValue((from, output), out int node)) return double.PositiveInfinity;
            if (!target.TryGetValue(destination, out int t)) return double.PositiveInfinity;
            var (distance, left) = Toward(destination, t);
            hops = left[node];
            return distance[node];
        }

        // the distances to a destination from every node (one search of the network, read off its tree), then the fewest
        // hand-overs on a shortest route: a breadth-first pass over the tracks that lie on one
        private (double[] distance, int[] hops) Toward(Element destination, int t)
        {
            if (toward.TryGetValue(destination, out var known)) return known;
            int n = ids.Count;
            var distance = new double[n];
            for (int i = 0; i < n; i++) distance[i] = network.GetTreeDistance(ids[t], ids[i], RouteTracks);
            var hops = new int[n];
            for (int i = 0; i < n; i++) hops[i] = int.MaxValue;
            hops[t] = 0;
            var queue = new Queue<int>();
            queue.Enqueue(t);
            while (queue.Count > 0)
            {
                int a = queue.Dequeue();
                foreach (var (b, length) in tracks[a])
                    if (hops[b] == int.MaxValue && TowardDestinationStrategy.Same(distance[a] + length, distance[b]))
                    {
                        hops[b] = hops[a] + 1;
                        queue.Enqueue(b);
                    }
            }
            return toward[destination] = (distance, hops);
        }

        /// <summary>True when some output of <paramref name="from"/> leads to <paramref name="destination"/>.</summary>
        public bool Reaches(Element from, Element destination)
        {
            foreach (var o in OutputsOf(from))
                if (!double.IsPositiveInfinity(Distance(from, o, destination))) return true;
            return false;
        }
    }

    /// <summary>
    /// Routing toward a destination: the item's label <see cref="DestinationLabel"/> (default <c>dest</c>) names the element
    /// it is going to, and each item goes to the output on the shortest route there — the output minimising
    /// <c>distance(output → destination) + LoadWeight × content(output)</c> over the model's connections
    /// (<see cref="DestinationRoutes"/>: conveyor lanes count their length, other elements 0 unless they say otherwise,
    /// <see cref="IRouteLength"/>). Equal costs go to the route with fewer hand-overs left, then to the first output in
    /// connection order; an output from which the destination cannot be reached is never chosen; an output is kept out by
    /// its own admission. No random draws, no memory: the choice is made again at each offer, so a waiting item follows the
    /// load as it changes.
    /// <para>This class requires room (<c>requireRoom</c>): the best output on a route that can take the item now; when none
    /// can, <see cref="FallbackOutput"/> (a recirculation) if it has room, else the item waits for the best output on its
    /// route. <see cref="TowardDestinationWaitStrategy"/> waits for the best output instead. With no route at all (no output
    /// leads there, the label is missing or names no element) the item goes to the fallback output; without one it waits
    /// and the model is warned once per element and value.</para>
    /// <para>A routing by rule (<see cref="IRuleRouting"/>): the output it names is over all the outputs, so a link that
    /// chooses before the hand-over (an exit reserved before the job, a carrier, a walk, a milk run) sends the item
    /// nowhere off its route, even when only one output has room.</para>
    /// </summary>
    public class TowardDestinationStrategy : IOutputStrategy, IRuleRouting
    {
        /// <summary>The label of the default destination.</summary>
        public const string DefaultLabel = "dest";

        private Dictionary<string, ModelWarning> warned;   // null = logged only (no model)
        private DestinationRoutes routes;

        public TowardDestinationStrategy(string destinationLabel = DefaultLabel, double loadWeight = 0, int fallbackOutput = -1)
        {
            if (double.IsNaN(loadWeight) || double.IsInfinity(loadWeight) || loadWeight < 0)
                throw new ArgumentException("The load weight of a destination routing must be a finite number ≥ 0.", nameof(loadWeight));
            DestinationLabel = string.IsNullOrWhiteSpace(destinationLabel) ? DefaultLabel : destinationLabel.Trim();
            LoadWeight = loadWeight;
            FallbackOutput = fallbackOutput < 0 ? -1 : fallbackOutput;
        }

        /// <summary>The item label naming the destination element.</summary>
        public string DestinationLabel { get; }
        /// <summary>Metres added per item already on an output (0 = distance only).</summary>
        public double LoadWeight { get; }
        /// <summary>The output (0-based, connection order) taken when no output on a route can be used; −1 = none.</summary>
        public int FallbackOutput { get; }
        /// <summary>True: only outputs with room now are candidates; false: the item waits for the best one.</summary>
        public virtual bool RequireRoom => true;

        public int SelectOutput(List<Element> outputs, Item item, Element source, OutputStrategyContext context)
        {
            int r = Route(outputs, item, source);
            if (r >= 0 && r < outputs.Count && outputs[r].CanAccept(item, source)) return r;
            if (r >= 0 && !RequireRoom) source?.Counters.HeldBack();   // read-only counter: held for its full best output
            return -1;
        }

        /// <summary>The output for <paramref name="item"/> over all of <paramref name="outputs"/>: the best on its route
        /// with room, else the fallback output with room, else the best on its route that admits it (it waits for room there);
        /// with no route, the fallback output (−1: none).</summary>
        public virtual int Route(List<Element> outputs, Item item, Element source)
        {
            int best = Best(outputs, item, source, true, out bool routed);
            if (best >= 0) return best;
            int f = Fallback(outputs, source);
            if (f >= 0 && HasRoom(outputs[f], item, source)) return f;
            if (routed || Leads(item, source)) return Best(outputs, item, source, false, out _);
            if (f < 0 && FallbackOutput < 0) Unroutable(item, source);
            return f;
        }

        /// <summary>The best output among those that can take the item now (<paramref name="needRoom"/>) or that admit it
        /// (−1: none); <paramref name="routed"/> tells whether any of <paramref name="outputs"/> leads to the destination.</summary>
        protected int Best(List<Element> outputs, Item item, Element source, bool needRoom, out bool routed)
        {
            routed = false;
            var dest = Destination(item, source);
            if (dest == null || outputs == null) return -1;
            var graph = Routes(source);
            int best = -1, bestHops = 0;
            double bestCost = 0;
            for (int i = 0; i < outputs.Count; i++)
            {
                var o = outputs[i];
                double distance = graph.Measure(source, o, dest, out int hops);
                if (double.IsPositiveInfinity(distance)) continue;
                routed = true;
                if (needRoom ? !HasRoom(o, item, source) : !o.ValidateInput(item, source)) continue;
                double cost = distance + LoadWeight * o.GetQueueLength();
                if (best < 0 || (Same(cost, bestCost) ? hops < bestHops : cost < bestCost)) { best = i; bestCost = cost; bestHops = hops; }
            }
            return best;
        }

        // room for the item now: it can enter, and the free room is not all promised to items carried there (a place promised
        // to this item is its own)
        private static bool HasRoom(Element o, Item item, Element source)
        {
            if (!o.CanAccept(item, source)) return false;
            if (o.RoomPromised == 0 || o.IsRoomPromised(item)) return true;
            int free = o.GetFreeCapacity();
            return free < 0 || free - o.RoomPromised > 0;
        }

        /// <summary>Two costs (or distances) equal to rounding: a tie, settled by the hand-overs left, then the order.</summary>
        internal static bool Same(double a, double b)
        {
            if (double.IsPositiveInfinity(a) || double.IsPositiveInfinity(b)) return a == b;
            return Math.Abs(a - b) <= 1e-9 * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b)));
        }

        /// <summary>The index of the fallback output in <paramref name="outputs"/> (the list may be a subset of the
        /// source's outputs, e.g. those with a free place), or −1.</summary>
        protected int Fallback(List<Element> outputs, Element source)
        {
            if (FallbackOutput < 0 || outputs == null) return -1;
            var all = source != null ? Routes(source).OutputsOf(source) : null;
            if (all != null && all.Count > 0) return FallbackOutput < all.Count ? outputs.IndexOf(all[FallbackOutput]) : -1;
            return FallbackOutput < outputs.Count ? FallbackOutput : -1;
        }

        /// <summary>True when some output of <paramref name="source"/> (all of them, not only those offered now) leads to the
        /// destination of <paramref name="item"/>.</summary>
        protected bool Leads(Item item, Element source)
        {
            var dest = Destination(item, source);
            return dest != null && Routes(source).Reaches(source, dest);
        }

        /// <summary>The destination element of <paramref name="item"/>, or null (no label, or a name no element has).</summary>
        public Element Destination(Item item, Element source)
        {
            string name = item?.GetLabelText(DestinationLabel);
            return string.IsNullOrEmpty(name) || source == null ? null : Routes(source).Find(name);
        }

        private DestinationRoutes Routes(Element source)
            => routes ?? (routes = DestinationRoutes.Of(source.GetSimClock().Context));

        // an item that can go nowhere waits for ever: say so once per element and destination (one whose route outputs are
        // only full, or not offered now, is not)
        protected void Unroutable(Item item, Element source)
        {
            if (Leads(item, source)) return;
            string name = item?.GetLabelText(DestinationLabel);
            string why = string.IsNullOrEmpty(name) ? $"the item has no label '{DestinationLabel}'"
                       : Routes(source).Find(name) == null ? $"its label {DestinationLabel} = '{name}' names no element of the model"
                       : $"no output leads to '{name}' (its label {DestinationLabel})";
            if (warned == null) warned = new Dictionary<string, ModelWarning>(StringComparer.Ordinal);
            if (warned.TryGetValue(name ?? "", out var told)) { told?.CountItem(item); return; }
            var clock = source?.GetSimClock();
            string at = clock != null ? "t=" + clock.GetSimulationTime().ToString("0.###", CultureInfo.InvariantCulture) + " " : "";
            string message = $"[SimuLean] {at}Element '{source?.Name}': cannot route item {item?.GetId().ToString() ?? "-"} toward a destination: {why}, " +
                             "and it has no fallback output; it waits, and later items like it wait too, without another warning.";
            if (clock != null) told = clock.Context.Warn(message); else SimLog.Warning(message);
            warned[name ?? ""] = told;
            told?.CountItem(item);
        }

        /// <summary>
        /// The build's check of the destination routings of a model (<see cref="Headless.HeadlessModelFactory.BuildModel"/>):
        /// builds the route graph now (at model start) and, for every value of a destination label known at build
        /// (<paramref name="labels"/>), warns when it names no element or when no routing reading that label reaches it and
        /// none has a fallback. A value one routing cannot reach is not a problem on its own (items bound there may never
        /// pass it); one that none reaches is.
        /// </summary>
        internal static void CheckAtBuild(SimContext model, SimuLean.Expressions.LabelWrites labels)
        {
            var routers = new List<(Element element, TowardDestinationStrategy strategy)>();
            foreach (var e in model.Elements)
                if (e.GetOutputStrategy() is TowardDestinationStrategy t) routers.Add((e, t));
            if (routers.Count == 0) return;
            var graph = DestinationRoutes.Build(model);
            foreach (var (e, t) in routers)
            {
                int n = graph.OutputsOf(e).Count;
                if (t.FallbackOutput >= n)
                    throw new FormatException($"Element '{e.Name}': outputStrategy.fallbackOutput = {t.FallbackOutput}, but it has {n} output(s): " +
                                              (n > 0 ? $"give one of 0 to {n - 1}, or −1 for none." : "give −1 (none)."));
            }
            var labelsRead = new List<string>();
            foreach (var (_, t) in routers) if (!labelsRead.Contains(t.DestinationLabel)) labelsRead.Add(t.DestinationLabel);
            foreach (string label in labelsRead)
            {
                var known = labels?.Known(label);
                if (known == null) continue;   // written at run time: checked when an item is routed
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var (value, by) in known)
                {
                    if (string.IsNullOrEmpty(value) || !seen.Add(value)) continue;
                    var dest = graph.Find(value);
                    if (dest == null)
                    {
                        model.Warn($"[SimuLean] Label {label} = '{value}' (set by {by}) names no element of the model: a routing toward it ({Names(routers, label)}) cannot find it.");
                        continue;
                    }
                    bool reached = false;
                    foreach (var (e, t) in routers)
                        if (t.DestinationLabel == label && (t.FallbackOutput >= 0 || graph.Reaches(e, dest))) { reached = true; break; }
                    if (!reached)
                        model.Warn($"[SimuLean] Label {label} = '{value}' (set by {by}): no routing toward it ({Names(routers, label)}) has an output that leads to '{value}', and none has a fallback output.");
                }
            }
        }

        private static string Names(List<(Element element, TowardDestinationStrategy strategy)> routers, string label)
        {
            var names = new List<string>();
            foreach (var (e, t) in routers) if (t.DestinationLabel == label) names.Add("'" + e.Name + "'");
            return string.Join(", ", names);
        }
    }

    /// <summary>Routing toward a destination that waits for the best output (<c>requireRoom</c> false): the output it names
    /// is the best on the route over every output that admits the item, full or not; the item waits for room there (the
    /// choice is made again at each offer). The fallback output is taken only when no output leads to the destination.</summary>
    public sealed class TowardDestinationWaitStrategy : TowardDestinationStrategy
    {
        public TowardDestinationWaitStrategy(string destinationLabel = DefaultLabel, double loadWeight = 0, int fallbackOutput = -1)
            : base(destinationLabel, loadWeight, fallbackOutput) { }

        public override bool RequireRoom => false;

        /// <summary>The best output on the route that admits <paramref name="item"/>, full or not; with no route, the fallback
        /// output (−1: none).</summary>
        public override int Route(List<Element> outputs, Item item, Element source)
        {
            int best = Best(outputs, item, source, false, out bool routed);
            if (best >= 0 || routed || Leads(item, source)) return best;
            int f = Fallback(outputs, source);
            if (f < 0 && FallbackOutput < 0) Unroutable(item, source);
            return f;
        }
    }
}
