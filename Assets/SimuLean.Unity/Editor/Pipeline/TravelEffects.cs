using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// What moving objects on the floor changes in a run, for <c>simulean_move</c> (one object, beside another or not) and
    /// its arrangement of the whole model: a place enters a run only through travel. A Straight or Grid team goes to an element's
    /// own place when the element has no location node (<c>SceneExtractor.AddAutoTravelPoints</c>) and starts at the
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
            var walkedTo = elements.Where(e => e.location == null).Select(e => e.name).ToList();
            if (walkedTo.Count > 0 && autoPointTeams.Count > 0)
                warnings.Add($"travel distances changed: {Names(walkedTo)} {(walkedTo.Count == 1 ? "has" : "have")} no location node, so a Straight / Grid " +
                             $"team goes to {(walkedTo.Count == 1 ? "its" : "their")} own place (the model's Straight / Grid teams: {Names(autoPointTeams.Select(t => t.name))}) — " +
                             "the walking times, and the results, change.");
            var located = elements.Where(e => e.location != null && !Inside(e.location.transform)).ToList();
            if (located.Count > 0)
                notes.Add("Travel uses the location node, which did not move: " +
                          string.Join(", ", located.Take(5).Select(e => $"'{e.name}' at '{e.location.NodeId}'")) + (located.Count > 5 ? $" and {located.Count - 5} more" : "") +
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
