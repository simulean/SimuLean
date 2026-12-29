using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// What moving objects on the floor changes in a run, for <c>simulean_move</c> (one object, beside another or not) and
    /// its arrangement of the whole model: a place enters a run only through travel. A Straight or Grid team goes to an element's
    /// own place when the element has no location node (<c>SceneExtractor.AddAutoTravelPoints</c>) and it has work there or
    /// brings to it, and starts at the
    /// team's own place when it has no home node; a transport track of automatic length measures the distance between its
    /// nodes. A location node, a home node and a track of manual length do not move with the object. The sentences
    /// (warnings "travel distances changed", notes for what did not change) are written here once.
    /// </summary>
    internal static class TravelEffects
    {
        /// <summary>The length of every track of automatic length of the networks of <paramref name="scene"/> (null: of the
        /// open scenes), keyed by its ends; with <paramref name="only"/>, the tracks with an end among those nodes; with
        /// <paramref name="at"/>, the nodes' places as given (a planned arrangement) instead of where they stand.</summary>
        internal static Dictionary<string, float> TrackLengths(Scene? scene = null, ICollection<UnityTransportNode> only = null,
                                                               Func<Transform, Vector3> at = null)
        {
            var lengths = new Dictionary<string, float>(StringComparer.Ordinal);
            if (only != null && only.Count == 0) return lengths;
            Vector3 Place(Transform t) => at != null ? at(t) : t.position;
            foreach (var net in UnityCompat.FindAll<UnityTransportNetwork>(true))
            {
                if (net == null || (scene != null && net.gameObject.scene != scene.Value)) continue;
                foreach (var e in net.edges ?? new List<UnityTransportNetwork.EdgeDefinition>())
                    if (e?.nodeA != null && e.nodeB != null && e.manualLength < 0 && (only == null || only.Contains(e.nodeA) || only.Contains(e.nodeB)))
                        lengths[TrackName(e)] = Vector3.Distance(Place(e.nodeA.transform), Place(e.nodeB.transform));
            }
            return lengths;
        }

        // the distances that a move leaves as they were: typed or filled in a matrix, or a track's manual length
        private static void Unmoved(IReadOnlyCollection<GameObject> moved, List<string> warnings)
            => warnings.AddRange(Kept(null, new HashSet<UnityTransportNode>(moved.SelectMany(m => m.GetComponentsInChildren<UnityTransportNode>(true))), (_, _, _) => true));

        private static List<string> Kept(Scene? scene, HashSet<UnityTransportNode> moved, Func<UnityEngine.Object, UnityTransportNode, UnityTransportNode, bool> kept)
        {
            var said = new List<string>();
            if (moved.Count == 0) return said;
            bool Told(UnityEngine.Object owner, UnityTransportNode a, UnityTransportNode b) => a != null && b != null && (moved.Contains(a) || moved.Contains(b)) && kept(owner, a, b);
            foreach (var m in UnityCompat.FindAll<UnityTravelMatrix>(true).Where(m => scene == null || m.gameObject.scene == scene.Value))
            {
                // filled again since: what it measures is where the nodes stand
                if (scene != null && m.Source != UnityTravelMatrix.FilledBy.Typed && !m.OlderThanScene()) continue;
                int n = m.entries.Count(e => e != null && Told(m, e.from, e.to));
                if (n > 0) said.Add(KeptText + $"{n} of the travel matrix '{m.name}' to the moved nodes are kept as " +
                                    $"{(m.Source == UnityTravelMatrix.FilledBy.Typed ? "typed: correct them" : "they were filled: fill it again")}.");
            }
            foreach (var net in UnityCompat.FindAll<UnityTransportNetwork>(true).Where(n => scene == null || n.gameObject.scene == scene.Value))
            {
                var manual = (net.edges ?? new List<UnityTransportNetwork.EdgeDefinition>())
                    .Where(e => e != null && e.manualLength >= 0 && Told(net, e.nodeA, e.nodeB)).Select(TrackName).ToList();
                if (manual.Count > 0) said.Add(KeptText + $"the tracks {Names(manual)} have a manual length.");
            }
            return said;
        }

        /// <summary>Where the elements, their location nodes and the distances written between nodes stand now. Called later, once a whole list of
        /// edits is done, it gives the sentences for what was left behind: an element that moved away from a node that stayed (a team that goes by
        /// the nodes still goes to where they stand), and the distances of a moved node that nobody corrected.</summary>
        internal static Func<List<string>> LeftBehind(Scene scene)
        {
            var stood = UnityCompat.FindAll<SElement>().Where(e => e.gameObject.scene == scene)
                .SelectMany(e => new[] { e.location, e.pickupLocation }.Where(n => n != null).Distinct().Select(n => (e, n, at: e.transform.position, node: n.transform.position))).ToList();
            var nodes = UnityCompat.FindAll<UnityTransportNode>(true).Where(n => n.gameObject.scene == scene).ToDictionary(n => n, n => n.transform.position);
            var written = Written(scene);
            return () =>
            {
                float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;
                var now = Written(scene);
                bool Corrected((UnityEngine.Object, UnityTransportNode, UnityTransportNode) k) => !now.TryGetValue(k, out float d) || !Mathf.Approximately(d, written[k]);
                var moved = new HashSet<UnityTransportNode>(nodes.Where(n => n.Key != null && (n.Key.transform.position - n.Value).sqrMagnitude > 1e-6f).Select(n => n.Key));
                var told = Kept(scene, moved, (owner, a, b) => written.ContainsKey((owner, a, b)) && !Corrected((owner, a, b)));

                var left = stood.Where(s => s.e != null && s.n != null && (s.e.location == s.n || s.e.pickupLocation == s.n)
                                            && Flat(s.n.transform.position, s.node) < MovedAway && Flat(s.e.transform.position, s.at) >= MovedAway
                                            && Flat(s.e.transform.position, s.n.transform.position) >= Flat(s.at, s.node) + MovedAway).ToList();
                var travelling = UnityCompat.FindAll<UnityResourceTeam>().Where(t => t.gameObject.scene == scene && t.travel != TeamTravel.Abstract)
                    .Select(t => ExtractionRules.UsesMatrix(t.travel, t.physicsEstimate))
                    .Concat(UnityCompat.FindAll<SElement>().Where(e => e.gameObject.scene == scene && e.walkBy != null && e.walkBy.IsUsed).Select(e => e.walkBy.route == WalkRoute.Matrix)).ToList();
                // where every distance is read from a matrix, one typed again between nodes that stayed says where the element is
                if (travelling.All(byMatrix => byMatrix))
                {
                    var attended = new HashSet<UnityTransportNode>(written.Keys
                        .Where(k => k.Item1 is UnityTravelMatrix m && m != null && m.Source == UnityTravelMatrix.FilledBy.Typed && !moved.Contains(k.Item2) && !moved.Contains(k.Item3) && Corrected(k))
                        .SelectMany(k => new[] { k.Item2, k.Item3 }));
                    left.RemoveAll(s => attended.Contains(s.n));
                }
                if (left.Count == 0 || travelling.Count == 0) return told;
                left = left.OrderBy(s => s.e.name, StringComparer.Ordinal).ToList();
                told.Add(LocationsLeftText + $"{string.Join(", ", left.Take(5).Select(s => $"'{s.e.name}' moved and its location node '{s.n.NodeId}' did not"))}" +
                         $"{(left.Count > 5 ? $" and {left.Count - 5} more" : "")}. A team goes to the node: move the node too (operation move), and correct or fill again the travel matrix it is in.");
                return told;
            };
        }

        // the distances written between two nodes, by what holds them: a matrix's entries, a network's manual lengths
        private static Dictionary<(UnityEngine.Object, UnityTransportNode, UnityTransportNode), float> Written(Scene scene)
        {
            var all = new Dictionary<(UnityEngine.Object, UnityTransportNode, UnityTransportNode), float>();
            foreach (var m in UnityCompat.FindAll<UnityTravelMatrix>(true).Where(m => m.gameObject.scene == scene))
                foreach (var e in m.entries) if (e?.from != null && e.to != null) all[(m, e.from, e.to)] = e.distance;
            foreach (var net in UnityCompat.FindAll<UnityTransportNetwork>(true).Where(n => n.gameObject.scene == scene))
                foreach (var e in net.edges ?? new List<UnityTransportNetwork.EdgeDefinition>())
                    if (e?.nodeA != null && e.nodeB != null) all[(net, e.nodeA, e.nodeB)] = e.manualLength;
            return all;
        }

        /// <summary>Whether <paramref name="warning"/> is one of the sentences of <see cref="LeftBehind"/>.</summary>
        internal static bool SaysLeftBehind(string warning)
            => warning != null && (warning.StartsWith(LocationsLeftText, StringComparison.Ordinal) || warning.StartsWith(KeptText, StringComparison.Ordinal));

        // how those sentences start
        private const string LocationsLeftText = "elements moved without their node, travel distances not changed: ";
        private const string KeptText = "travel distances not changed: ";

        // an element this much farther (m) from its node than before has left it behind
        private const float MovedAway = 0.5f;

        private static string TrackName(UnityTransportNetwork.EdgeDefinition e) => $"{e.nodeA.NodeId} <-> {e.nodeB.NodeId}";

        /// <summary>
        /// The effects of moving <paramref name="moved"/> (each with what it holds): <paramref name="warnings"/> for what a run
        /// now does differently, <paramref name="notes"/> for what it does not. <paramref name="one"/> = a single object moved
        /// by hand (it also says when the place does not enter a run: a tool, a team that does not travel Straight);
        /// otherwise the networks with nodes left behind by the move are named, with how to re-lay them.
        /// </summary>
        internal static void Describe(IReadOnlyCollection<GameObject> moved, Dictionary<string, float> before, Dictionary<string, float> after,
                                      List<string> warnings, List<string> notes, bool one)
        {
            bool Inside(Transform t) => moved.Any(m => t.IsChildOf(m.transform));
            var autoPointTeams = UnityCompat.FindAll<UnityResourceTeam>()
                                      .Where(t => t != null && t.gameObject.activeInHierarchy && ExtractionRules.UsesAutoPoints(t.travel)).ToList();
            var elements = moved.SelectMany(m => m.GetComponentsInChildren<SElement>(true)).Distinct().ToList();
            var nodes = new HashSet<UnityTransportNode>(moved.SelectMany(m => m.GetComponentsInChildren<UnityTransportNode>(true)));
            var reach = ReachOf(elements.Count + nodes.Count > 0 ? autoPointTeams : new List<UnityResourceTeam>());
            var served = reach.Served;
            var all = UnityCompat.FindAll<SElement>().Where(e => e.gameObject.activeInHierarchy).OrderBy(e => e.name, StringComparer.Ordinal).ToList();
            var walkers = all.Where(WalksOnAGrid).ToList();
            var destinations = walkers.Count > 0 ? Destinations(all) : null;
            List<string> WalkedFrom(Func<SElement, bool> here) => walkers.Where(w => here(w) || destinations(w).Any(here)).Select(w => w.name).ToList();
            var walkedTo = elements.Where(e => e.location == null && served.Contains(e)).Select(e => e.name).ToList();
            if (walkedTo.Count > 0)
                warnings.Add($"travel distances changed: {Names(walkedTo)} {(walkedTo.Count == 1 ? "has" : "have")} no location node, so a Straight / Grid " +
                             $"team goes to {(walkedTo.Count == 1 ? "its" : "their")} own place (the model's Straight / Grid teams: {Names(autoPointTeams.Select(t => t.name))}) — " +
                             "the walking times, and the results, change.");
            // without a location node, an element is a place of the run only when a team needs it to be one
            var byItems = elements.Where(e => autoPointTeams.Count > 0 && e.location == null && !(e is ICompositeElement) && !served.Contains(e)
                                              && WalkedFrom(x => x == e).Count > 0).ToList();
            if (byItems.Count > 0)
                warnings.Add($"travel distances changed: {Names(byItems.Select(e => e.name))} {(byItems.Count == 1 ? "has" : "have")} no location node, so " +
                             $"the items that walk from {Names(WalkedFrom(byItems.Contains))} go from place to place as the elements stand — the walking times, and the results, change.");
            var own = elements.Where(e => e.location != null && served.Contains(e) && HasOwnPlaces(e, reach)).Select(e => e.name).ToList();
            if (own.Count > 0)
                warnings.Add($"travel distances changed: {Names(own)} moved with places of {(own.Count == 1 ? "its" : "their")} own (lanes, slots or work places without a node) where a Straight / Grid team goes " +
                             $"(the model's: {Names(autoPointTeams.Select(t => t.name))}) — the walking times, and the results, change.");
            var maybe = elements.Where(e => e.location == null && reach.Maybe.Contains(e)).Select(e => e.name).ToList();
            if (maybe.Count > 0)
                warnings.Add($"travel distances may change: {Names(maybe)} {(maybe.Count == 1 ? "is" : "are")} named with a Straight / Grid team in a setting that does not say where the team goes: compare a run.");
            // nodes that a team or the items walk to by where they stand (a track or a matrix says its own distances below)
            if (nodes.Count > 0)
            {
                bool At(SElement e) => e.location != null && nodes.Contains(e.location) || e.pickupLocation != null && nodes.Contains(e.pickupLocation);
                var byGrid = WalkedFrom(At);
                var walked = new HashSet<SElement>(walkers.Count > 0 ? walkers.Concat(walkers.SelectMany(destinations)) : walkers);
                var there = all.Where(e => At(e) && (walked.Contains(e) || served.Contains(e))).ToList();
                var stand = there.Select(e => e.name).ToList();
                var who = new List<string>();
                if (there.Any(served.Contains)) who.Add($"a Straight / Grid team that serves {(stand.Count == 1 ? "it" : "them")} (the model's: {Names(autoPointTeams.Select(t => t.name))})");
                if (byGrid.Count > 0) who.Add($"the items that walk from {Names(byGrid)}");
                if (stand.Count > 0 && who.Count > 0)
                    warnings.Add($"travel distances changed: {Names(nodes.Where(n => there.Any(e => e.location == n || e.pickupLocation == n)).Select(n => n.name))} " +
                                 $"{(nodes.Count(n => there.Any(e => e.location == n || e.pickupLocation == n)) == 1 ? "is" : "are")} the location of {Names(stand)}, and where it stands is where they go: {string.Join(" and ", who)} — " +
                                 "the walking times, and the results, change.");
                // the places its team works at, instead of its location
                var worked = all.Where(e => !At(e) && served.Contains(e) && e.workNodes != null && e.workNodes.Any(n => n != null && nodes.Contains(n))).ToList();
                if (worked.Count > 0)
                {
                    var places = nodes.Where(n => worked.Any(e => e.workNodes.Contains(n))).Select(n => n.name).ToList();
                    warnings.Add($"travel distances changed: {Names(places)} {(places.Count == 1 ? "is a work node" : "are work nodes")} of {Names(worked.Select(e => e.name))}, where a Straight / Grid team works " +
                                 $"(the model's: {Names(autoPointTeams.Select(t => t.name))}) — the walking times, and the results, change.");
                }
                // the other places they go to: a tour's stops and depot, and what a setting of an element they serve, or of a team, names
                foreach (var (name, setting, places) in all.Where(e => served.Contains(e) || e is UnityMilkRun tour && reach.Stops.Overlaps(Stops(tour))).Cast<MonoBehaviour>().Concat(reach.Teams)
                             .SelectMany(c => References(c).Where(r => r.to is UnityTransportNode n && nodes.Contains(n) && !OtherwiseTold.Contains(r.field))
                                                           .GroupBy(r => r.field).Select(g => (c.name, g.Key, g.Select(r => r.to.name).Distinct().ToList()))))
                    warnings.Add($"travel distances may change: {Names(places)} {(places.Count == 1 ? "is a place" : "are places")} of '{name}' ({setting}), where a Straight / Grid team goes when it needs it " +
                                 $"(the model's: {Names(autoPointTeams.Select(t => t.name))}): the walking times, and the results, change with it.");
                foreach (var t in autoPointTeams.Concat(reach.AtHome).Distinct())
                {
                    int members = t.members.Count(m => m != null && m.homeNode != null && nodes.Contains(m.homeNode));
                    if (t.homeNode != null && nodes.Contains(t.homeNode) || members > 0)
                        warnings.Add($"travel distances changed: '{(t.homeNode != null && nodes.Contains(t.homeNode) ? t.homeNode : t.members.First(m => m?.homeNode != null && nodes.Contains(m.homeNode)).homeNode).name}' is the home node of " +
                                     $"'{t.name}'{(t.homeNode != null && nodes.Contains(t.homeNode) ? "" : $" ({members} of its members)")}: {(reach.AtHome.Contains(t) ? "who repairs or cleans them goes there — the walking times" : "they start from it — their first walks")}, and the results, change.");
                }
            }
            var located = elements.SelectMany(e => new[] { (e.name, node: e.location), (e.name, node: e.pickupLocation) })
                                  .Where(e => e.node != null && !Inside(e.node.transform)).ToList();
            if (located.Count > 0)
                notes.Add("Travel uses the location node, which did not move: " +
                          string.Join(", ", located.Take(5).Select(e => $"'{e.name}' at '{e.node.NodeId}'")) + (located.Count > 5 ? $" and {located.Count - 5} more" : "") +
                          " (move the node with simulean_move to change distances).");
            var teams = moved.SelectMany(m => m.GetComponentsInChildren<UnityResourceTeam>(true)).Distinct().ToList();
            var starting = teams.Where(t => ExtractionRules.UsesAutoPoints(t.travel) && t.homeNode == null).Select(t => t.name).ToList();
            if (starting.Count > 0)
                warnings.Add($"travel distances changed: the Straight / Grid {(starting.Count == 1 ? "team" : "teams")} {Names(starting)} " +
                             $"{(starting.Count == 1 ? "has" : "have")} no home node, so {(starting.Count == 1 ? "its" : "their")} members start from the team's place — " +
                             "their first walks, and the results, change.");
            foreach (var team in teams)
            {
                if (team.homeNode != null && !Inside(team.homeNode.transform))
                    notes.Add($"The members of '{team.name}' start at its home node '{team.homeNode.NodeId}', which did not move.");
                else if (one && !ExtractionRules.UsesAutoPoints(team.travel))
                    notes.Add($"'{team.name}' travels {team.travel}: the team's own place does not change a run.");
            }
            var changed = after.Where(kv => before.TryGetValue(kv.Key, out float b) && Math.Abs(b - kv.Value) > 1e-3f)
                               .Select(kv => $"{kv.Key} {M(before[kv.Key])} → {M(kv.Value)} m").ToList();
            if (changed.Count > 0)
                warnings.Add($"travel distances changed: the tracks now measure {string.Join(", ", changed.Take(10))}" +
                             $"{(changed.Count > 10 ? $" and {changed.Count - 10} more" : "")} — every travel over them, and the results, change.");
            Unmoved(moved, warnings);
            if (one && elements.Count == 0 && teams.Count == 0 && !moved.Any(m => m.GetComponentInChildren<UnityTransportNode>(true) != null))
                notes.Add($"'{moved.First().name}' is a tool: its place does not change a run.");
            if (one) return;

            // the networks' nodes left behind: a track between a node that moved and one that stayed
            var movedNodes = new HashSet<UnityTransportNode>(moved.SelectMany(m => m.GetComponentsInChildren<UnityTransportNode>(true)));
            if (movedNodes.Count == 0) return;
            foreach (var net in UnityCompat.FindAll<UnityTransportNetwork>(true))
            {
                if (net == null) continue;
                var stayed = new List<string>();
                foreach (var e in net.edges ?? new List<UnityTransportNetwork.EdgeDefinition>())
                {
                    if (e?.nodeA == null || e.nodeB == null) continue;
                    bool a = movedNodes.Contains(e.nodeA), b = movedNodes.Contains(e.nodeB);
                    if (a == b) continue;
                    string still = (a ? e.nodeB : e.nodeA).name;
                    if (!stayed.Contains(still)) stayed.Add(still);
                }
                if (stayed.Count > 0)
                    notes.Add($"The network '{net.name}' needs re-laying: {Names(stayed)} {(stayed.Count == 1 ? "belongs" : "belong")} to no moved element and kept " +
                              $"{(stayed.Count == 1 ? "its" : "their")} place, so {(stayed.Count == 1 ? "its tracks" : "their tracks")} to the moved nodes changed. " +
                              "Put each beside what it serves — simulean_move object=<node> near=<element> side=front gap=1, or all of them in one " +
                              "simulean_apply with move operations {\"op\": \"move\", \"object\": <node>, \"near\": <element>, \"side\": \"front\"}.");
            }
        }

        /// <summary>Where the members of some teams go in a run, read from the settings that send them (<see cref="ReachOf"/>).</summary>
        internal sealed class Reach
        {
            /// <summary>The teams, and those whose crews or repairs take them to where these work.</summary>
            public readonly HashSet<UnityResourceTeam> Teams = new HashSet<UnityResourceTeam>();
            /// <summary>Teams without a position that they repair or turn round: at their home node.</summary>
            public readonly HashSet<UnityResourceTeam> AtHome = new HashSet<UnityResourceTeam>();
            /// <summary>The elements they go to.</summary>
            public readonly HashSet<SElement> Served = new HashSet<SElement>();
            /// <summary>The elements that a setting this check does not know names with one of them: they may go there.</summary>
            public readonly HashSet<SElement> Maybe = new HashSet<SElement>();
            /// <summary>The nodes of the tours they drive.</summary>
            public readonly HashSet<UnityTransportNode> Stops = new HashSet<UnityTransportNode>();
        }

        // the teams that a use of resources asks for members: its own only when a requirement (or no requirement) leaves the team to it
        private static IEnumerable<UnityResourceTeam> TeamsOf(UnityResourceTeam own, List<ResourceRequirementSpec> requirements)
        {
            var asked = (requirements ?? new List<ResourceRequirementSpec>()).Where(r => r != null).Select(r => r.team != null ? r.team : own).ToList();
            return (asked.Count > 0 ? asked : new List<UnityResourceTeam> { own }).Where(t => t != null);
        }

        private static IEnumerable<UnityResourceTeam> TeamsOf(ResourceUse use)
            => use != null && use.IsUsed ? TeamsOf(use.team, use.requirements) : Enumerable.Empty<UnityResourceTeam>();

        /// <summary>The teams that work at <paramref name="e"/>: its process, its setups, the tasks of an assembly station, the operators of
        /// a paced line's stations. Who carries from it is not one of them.</summary>
        internal static IEnumerable<UnityResourceTeam> WorkersOf(SElement e)
        {
            var teams = new List<UnityResourceTeam>();
            if (e is IProcessResourceUser) teams.AddRange(TeamsOf(e.processBy));
            if (e is ISetupUser su && su.Setup != null && su.Setup.IsUsed) teams.AddRange(TeamsOf(su.Setup.setupBy));
            if (e is UnityAssemblyStation station)
                foreach (var task in station.tasks.Where(t => t?.requirements != null && t.requirements.Count > 0)) teams.AddRange(TeamsOf(e.processBy?.team, task.requirements));
            if (e is UnityAssemblyStation lifted)
                teams.AddRange(lifted.tasks.Where(t => t?.loads != null).SelectMany(t => t.loads).Where(l => l?.team != null).Select(l => l.team));
            if (e is UnityPacedLine line)
                teams.AddRange(line.stations.Where(s => s != null && s.hasWork && s.operators != null).Select(s => s.operators));
            return teams;
        }

        // the settings that name a team and are read above, or by the carrying below
        private static readonly HashSet<string> readSettings = new HashSet<string> { nameof(SElement.processBy), "setup", nameof(SElement.transportBy) };

        // nodes with a sentence of their own
        private static readonly HashSet<string> OtherwiseTold = new HashSet<string>
            { nameof(SElement.location), nameof(SElement.pickupLocation), nameof(SElement.workNodes), nameof(UnityResourceTeam.homeNode), nameof(UnityResourceTeam.members) };

        private static IEnumerable<UnityTransportNode> Stops(UnityMilkRun tour) => tour.stops.Where(s => s?.node != null).Select(s => s.node).Append(tour.depotNode);

        /// <summary>Whether where the team goes is known from <paramref name="setting"/> of an element of this type.</summary>
        internal static bool Knows(Type element, string setting)
            => readSettings.Contains(setting) || setting == nameof(UnityAssemblyStation.tasks) && typeof(UnityAssemblyStation).IsAssignableFrom(element)
               || setting == nameof(UnityPacedLine.stations) && typeof(UnityPacedLine).IsAssignableFrom(element);

        private static readonly Dictionary<Type, bool> unknownSettings = new Dictionary<Type, bool>();
        private static bool HasUnknownSettings(Type element)
            => unknownSettings.TryGetValue(element, out bool has) ? has : unknownSettings[element] = TeamSettings(element).Any(f => !Knows(element, f));

        /// <summary>The settings of a component of this type that can hold a team, itself or in a record of theirs.</summary>
        internal static IEnumerable<string> TeamSettings(Type component)
        {
            bool Holds(Type t, int depth)
            {
                if (t.IsArray) t = t.GetElementType();
                else if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>)) t = t.GetGenericArguments()[0];
                if (typeof(Component).IsAssignableFrom(t)) return t == typeof(UnityResourceTeam);
                return depth < 10 && Fields(t).Any(f => Holds(f.FieldType, depth + 1));
            }
            return Fields(component).Where(f => Holds(f.FieldType, 0)).Select(f => f.Name);
        }

        /// <summary>The elements that take their items from an element by a setting of their own, and not by its next elements.</summary>
        private static IEnumerable<SElement> SourcesOf(SElement e)
        {
            IEnumerable<SElement> from = e switch
            {
                UnityAssemblyStation a => a.materialSources,
                UnityPickingStation p => p.stockSources,
                UnityPacedLine l => l.stations.Where(s => s?.feeders != null).SelectMany(s => s.feeders),
                UnitySequencingStation s => s.orderSources.Concat(s.pieceSources),
                _ => null
            };
            return (from ?? Enumerable.Empty<SElement>()).Where(x => x != null);
        }

        private static IEnumerable<UnitySimList> ListsOf(SElement e)
        {
            if (e.PullList != null) yield return e.PullList;
            if (e is UnityCombiner c)
                foreach (var i in c.listInputs.Where(i => i?.list != null)) yield return i.list;
            if (e is UnitySequencingStation s && s.pieceList?.list != null) yield return s.pieceList.list;
        }

        // the elements that the items of an element go to, one after another by a team or on foot
        private static Func<SElement, IEnumerable<SElement>> Destinations(List<SElement> all)
        {
            var takers = all.SelectMany(e => SourcesOf(e).Select(from => (from, e))).ToLookup(x => x.from, x => x.e);
            return e => (e.nextElements ?? new List<SElement>()).Concat(e is UnityPickingStation p ? p.returnsDestinations : new List<SElement>())
                                                               .Where(n => n != null).Concat(takers[e]);
        }

        // the elements whose items walk by themselves on a grid: to where the next one stands (a team that carries them goes first)
        private static bool WalksOnAGrid(SElement e)
            => e.walkBy != null && e.walkBy.IsUsed && e.walkBy.route == WalkRoute.Grid && e.PushList == null && !(e.transportBy != null && e.transportBy.IsUsed);

        /// <summary>
        /// Where the members of <paramref name="teams"/> go: to an element they work at (<see cref="WorkersOf"/>), that they repair, from which
        /// they carry and to which they bring (its next elements, the ones that take from it, the ones that pull from its list), the stops of
        /// their tours, and to where the teams they repair or turn round are. A component that only names a team and an element — a study's
        /// metric, a reaction, a calibration — sends nobody.
        /// </summary>
        internal static Reach ReachOf(IEnumerable<UnityResourceTeam> teams)
        {
            var reach = new Reach();
            reach.Teams.UnionWith(teams);
            if (reach.Teams.Count == 0) return reach;
            bool Going(IEnumerable<UnityResourceTeam> some) => some.Any(reach.Teams.Contains);
            var repairs = UnityCompat.FindAll<UnityDowntime>().Where(d => d.downtimeEnabled && d.kind != UnityDowntime.DowntimeKind.Shift && d.repairBy != null && d.repairBy.IsUsed).ToList();
            var others = UnityCompat.FindAll<UnityResourceTeam>().ToList();
            for (int before = -1; before != reach.Teams.Count;)
            {
                before = reach.Teams.Count;
                var attended = repairs.Where(d => Going(TeamsOf(d.repairBy))).SelectMany(d => d.teamTargets ?? new List<UnityResourceTeam>())
                    .Concat(others.Where(t => t.turnaround != null && Going(TeamsOf(t.turnaround.team, t.turnaround.requirements)))).Where(t => t != null).ToList();
                foreach (var t in attended) (t.travel == TeamTravel.Abstract ? reach.AtHome : reach.Teams).Add(t);
            }
            foreach (var d in repairs.Where(d => Going(TeamsOf(d.repairBy)))) reach.Served.UnionWith(d.targets.Where(e => e != null));

            var all = UnityCompat.FindAll<SElement>().ToList();
            var pullers = all.SelectMany(e => ListsOf(e).Distinct().Select(l => (l, e))).ToLookup(x => x.l, x => x.e);
            var destinations = Destinations(all);
            foreach (var e in all)
            {
                if (Going(WorkersOf(e))) reach.Served.Add(e);
                if (e.transportBy != null && Going(TeamsOf(e.transportBy)))
                {
                    if (e is UnityMilkRun tour) Tour(tour, reach);
                    else
                    {
                        reach.Served.Add(e);
                        reach.Served.UnionWith(e.PushList != null ? pullers[e.PushList] : destinations(e));
                    }
                }
                if (!HasUnknownSettings(e.GetType())) continue;
                var unknown = References(e).Where(r => !Knows(e.GetType(), r.field)).ToList();
                if (!unknown.Any(r => r.to is UnityResourceTeam t && reach.Teams.Contains(t))) continue;
                reach.Maybe.Add(e);
                reach.Maybe.UnionWith(unknown.Select(r => r.to).OfType<SElement>());
            }
            reach.Maybe.ExceptWith(reach.Served);
            return reach;
        }

        // a train goes to its stops' nodes; one without stands where the stop's first destination does, else where its empties wait
        private static void Tour(UnityMilkRun tour, Reach reach)
        {
            foreach (var stop in tour.stops.Where(s => s != null))
            {
                if (stop.node != null) { reach.Stops.Add(stop.node); continue; }
                var at = tour.flows.FirstOrDefault(f => f != null && f.stop == stop.name)?.destination;
                if (at == null) at = stop.emptiesOrigins?.FirstOrDefault(e => e != null);
                if (at != null) reach.Served.Add(at);
            }
            if (tour.depotNode != null) reach.Stops.Add(tour.depotNode);
            else if (tour.flows.FirstOrDefault(f => f?.origin != null)?.origin is SElement origin) reach.Served.Add(origin);
        }

        /// <summary>The elements where one of the teams goes, or may go (<see cref="ReachOf"/>).</summary>
        internal static HashSet<SElement> ServedBy(IEnumerable<UnityResourceTeam> teams)
        {
            var reach = ReachOf(teams);
            return new HashSet<SElement>(reach.Served.Concat(reach.Maybe));
        }

        // it gives the run places of its own beside its location, where a team goes: they move with it whatever its location node does
        private static bool HasOwnPlaces(SElement e, Reach reach)
            => e is UnityStorageSystem store && store.AutoLaneNodes && store.ResolveLanes().Any(l => l.NodeId != null && l.NodeId.StartsWith("lane:", StringComparison.Ordinal))
               || e is UnityResequencingBuffer bank && bank.SlotsAreNodes
               || e is UnityPacedLine && WorkersOf(e).Any(reach.Teams.Contains)
               || (e.workNodes == null || !e.workNodes.Exists(n => n != null)) && SceneExtractor.ArmsWorkHere(e);

        /// <summary>The components that <paramref name="mb"/> refers to in its settings, each with the field of the component it is in. Read
        /// from the fields themselves: a serialized object of each component would take most of a list of moves.</summary>
        internal static List<(string field, Component to)> References(MonoBehaviour mb)
        {
            var found = new List<(string, Component)>();
            void Walk(object value, string field, int depth)
            {
                if (value is Component c) { if (c != null) found.Add((field, c)); }
                else if (value is IList list) { if (depth < 10) foreach (object one in list) Walk(one, field, depth + 1); }
                else if (value != null && !(value is UnityEngine.Object) && depth < 10)
                    foreach (var f in Fields(value.GetType())) Walk(f.GetValue(value), field, depth + 1);
            }
            foreach (var f in Fields(mb.GetType())) Walk(f.GetValue(mb), f.Name, 0);
            return found;
        }

        // the settings of a component, or of a record of its own, that may refer to a component: its serialized fields of such a type,
        // of a record or of a list of either
        private static readonly Dictionary<Type, List<FieldInfo>> fields = new Dictionary<Type, List<FieldInfo>>();
        private static List<FieldInfo> Fields(Type type)
        {
            if (fields.TryGetValue(type, out var known)) return known;
            bool May(Type t)
            {
                if (t.IsArray) t = t.GetElementType();
                else if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>)) t = t.GetGenericArguments()[0];
                return typeof(Component).IsAssignableFrom(t)
                       || !t.IsPrimitive && !t.IsEnum && t != typeof(string) && t.IsSerializable && !typeof(UnityEngine.Object).IsAssignableFrom(t);
            }
            var all = new List<FieldInfo>();
            for (var t = type; t != null && t != typeof(MonoBehaviour) && t != typeof(object); t = t.BaseType)
                all.AddRange(t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                              .Where(f => !f.IsNotSerialized && (f.IsPublic || f.IsDefined(typeof(SerializeField), false)) && May(f.FieldType)));
            return fields[type] = all;
        }

        /// <summary>Names quoted and listed, the first five and how many more.</summary>
        internal static string Names(IEnumerable<string> names)
        {
            var list = names.ToList();
            return list.Count <= 5 ? string.Join(", ", list.Select(n => $"'{n}'"))
                                   : string.Join(", ", list.Take(5).Select(n => $"'{n}'")) + $" and {list.Count - 5} more";
        }

        private static string M(float metres) => metres.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
