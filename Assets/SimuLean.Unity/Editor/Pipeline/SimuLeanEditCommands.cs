using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The inverse commands of the SimuLean MCP: undo a connection, remove an object, rename one — so an agent
    /// that must correct its model never falls back to the generic editor tools. Each is one undo step and answers what it
    /// changed besides the object itself (references cleared, texts that still name it).
    /// </summary>
    public static class SimuLeanEditCommands
    {
        private const string Tag = "simulean";

        [CliCommand("simulean_disconnect", "Undo simulean_connect: 'to' leaves the Next Elements of 'from' (the outputs after it move " +
                                           "up one index); between two transport nodes, their track is removed. Undoable.", Tags = new[] { Tag })]
        public static object Disconnect(
            [CliArg("from", "Upstream element (name or path).", Required = true)] string from,
            [CliArg("to", "Downstream element (name or path).", Required = true)] string to)
            => AgentReply.Of(() => DisconnectOf(from, to));

        internal static object DisconnectOf(string from, string to)
        {
            GameObject fa = SimuLeanCommands.FindObject(from), tb = SimuLeanCommands.FindObject(to);
            var na = fa.GetComponent<UnityTransportNode>();
            var nb = tb.GetComponent<UnityTransportNode>();
            if (na != null && nb != null)
            {
                bool Track(UnityTransportNetwork.EdgeDefinition e) => (e.nodeA == na && e.nodeB == nb) || (e.nodeA == nb && e.nodeB == na);
                var net = UnityCompat.FindAll<UnityTransportNetwork>(true).FirstOrDefault(n => n != null && n.edges.Any(Track))
                          ?? throw new ArgumentException($"No track between '{na.name}' and '{nb.name}'.");
                Undo.RegisterCompleteObjectUndo(net, "Disconnect " + na.name);
                net.edges.RemoveAll(Track);
                EditorUtility.SetDirty(net);
                EditorSceneManager.MarkSceneDirty(net.gameObject.scene);
                return new { network = net.name, removed = na.name + " <-> " + nb.name };
            }
            var a = fa.GetComponent<SElement>() ?? throw new ArgumentException($"'{from}' is not a SimuLean element.");
            var b = tb.GetComponent<SElement>() ?? throw new ArgumentException($"'{to}' is not a SimuLean element.");
            int i = a.nextElements == null ? -1 : a.nextElements.IndexOf(b);
            if (i < 0)
                throw new ArgumentException($"'{a.name}' does not send to '{b.name}' (its next elements: " +
                                            $"{(a.nextElements == null || a.nextElements.Count == 0 ? "none" : string.Join(", ", a.nextElements.Where(n => n != null).Select(n => n.name)))}).");
            var warnings = new List<string>();
            Undo.RegisterCompleteObjectUndo(a, "Disconnect " + a.name);
            a.nextElements.RemoveAt(i);
            if (i < a.nextElements.Count)
                warnings.Add($"The outputs of '{a.name}' after '{b.name}' moved up one index: routing by index (round robin, " +
                             "probability weights, an expression's output number) now reads them one place earlier.");
            EditorUtility.SetDirty(a);
            EditorSceneManager.MarkSceneDirty(a.gameObject.scene);
            return new { from = a.name, next = a.nextElements.Where(e => e != null).Select(e => e.name).ToList(), warnings };
        }

        [CliCommand("simulean_reorder", "Put the Next Elements of an element in a new order (the order routing by index reads: round " +
                                        "robin, probability weights, an expression's output number): 'next' lists the same elements, " +
                                        "';'-separated, in their new order. Undoable.", Tags = new[] { Tag })]
        public static object Reorder(
            [CliArg("object", "The element whose Next Elements are reordered (name or path).", Required = true)] string @object,
            [CliArg("next", "Its Next Elements in their new order, e.g. 'Line B;Line A' (every one of them, each once).", Required = true)] string next)
            => AgentReply.Of(() => ReorderOf(@object, next));

        internal static object ReorderOf(string name, string next)
        {
            var go = SimuLeanCommands.FindObject(name);
            var a = go.GetComponent<SElement>() ?? throw new ArgumentException($"'{name}' is not a SimuLean element.");
            var current = (a.nextElements ?? new List<SElement>()).Where(e => e != null).ToList();
            string Now() => current.Count == 0 ? "none" : string.Join(";", current.Select(e => e.name));
            var order = new List<SElement>();
            foreach (string part in (next ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).Where(p => p.Length > 0))
            {
                var hit = current.Where(e => e.name == part || SimuLeanCommands.PathOf(e.transform) == part).ToList();
                if (hit.Count == 0) throw new ArgumentException($"next: '{part}' is not a Next Element of '{a.name}' (its next elements: {Now()}).");
                var e = hit.FirstOrDefault(h => !order.Contains(h))
                        ?? throw new ArgumentException($"next: '{part}' is listed twice (its next elements: {Now()}).");
                order.Add(e);
            }
            if (order.Count != current.Count)
                throw new ArgumentException($"next: give every Next Element of '{a.name}' once, in the new order — {order.Count} of {current.Count} " +
                                            $"given (its next elements: {Now()}).");
            Undo.IncrementCurrentGroup();                       // its own undo step (a simulean_apply collapses its steps)
            Undo.SetCurrentGroupName("Reorder " + a.name);
            Undo.RegisterCompleteObjectUndo(a, "Reorder " + a.name);
            a.nextElements = order;
            EditorUtility.SetDirty(a);
            EditorSceneManager.MarkSceneDirty(a.gameObject.scene);
            return new { @object = a.name, next = order.Select(e => e.name).ToList() };
        }

        [CliCommand("simulean_remove","Delete a SimuLean object (element, team, list, data table, reaction, tool…) with what it " +
                                       "contains; every reference to it in other objects (Next Elements, processBy.team, pushToList, " +
                                       "dataTable, reaction / downtime targets…) is cleared and listed (a transport node's tracks are " +
                                       "removed with it), and texts that still name it " +
                                       "are warned. Decoration — a placed library model, a marker, an instance of a project prefab " +
                                       "(a placeholder), an instance whose prefab is missing (by its plain name) in the active scene — is " +
                                       "removed as it is; never an asset, a part of a prefab instance or an object of another scene. " +
                                       "objects='A;B' removes several; missing=true removes the instances whose prefab is missing (of the " +
                                       "names given, else all of the active scene's). One undo step.", Tags = new[] { Tag })]
        public static object Remove([CliArg("object", "The object (name or path).")] string @object = "",
            [CliArg("key", "Not taken: the whole object is removed. Given, nothing is removed and the answer says how to clear a field.")] string key = "",
            [CliArg("objects", "Several objects 'A;B' (names or paths), removed in one undo step.")] string objects = "",
            [CliArg("missing", "true = remove the instances whose prefab asset no longer exists: those named by object / objects (every one " +
                               "of each name, by its plain name), else every one in the active scene. simulean_validate lists them.")] bool missing = false)
            => AgentReply.Of(() =>
            {
                // the MCP server drops arguments a command does not declare: a 'key' meant to remove one field deleted the
                // whole object, so it is declared only to be refused
                if (!string.IsNullOrWhiteSpace(key))
                    throw new ArgumentException($"simulean_remove deletes the whole object '{@object}' and takes no key: nothing was removed. " +
                                                $"To clear '{key}', set it empty: simulean_apply operations=[{{\"op\": \"set\", \"object\": \"{@object}\", " +
                                                $"\"key\": \"{key}\", \"value\": \"\"}}] (a list: simulean_set value=[]; some of its items: " +
                                                "simulean_set key=<list>[index, id or field=pattern] remove=true).");
                var names = new List<string>();
                if (!string.IsNullOrWhiteSpace(@object)) names.Add(@object.Trim());
                names.AddRange(SimuLeanCommands.NameList(objects));
                if (missing) return RemoveMissing(names);
                if (names.Count == 0) throw new ArgumentException("simulean_remove: give object=, objects='A;B' or missing=true.");
                if (names.Count == 1) return RemoveOf(names[0]);
                Undo.IncrementCurrentGroup();
                int group = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName("Remove " + names.Count + " objects");
                var removed = new List<object>();
                try { foreach (var n in names) removed.Add(RemoveOf(n)); }
                finally { Undo.CollapseUndoOperations(group); }
                return new { count = removed.Count, removed };
            });

        /// <summary><c>missing=true</c>: the instances of the active scene whose prefab is missing — of the plain names given
        /// (every one of each), else all — removed in one undo step, each named with its GUID.</summary>
        internal static object RemoveMissing(List<string> names)
        {
            var scene = EditorSceneManager.GetActiveScene();
            var all = SceneIntegrity.MissingPrefabs(scene);
            var targets = names.Count == 0 ? all
                : all.Where(g => names.Contains(SceneIntegrity.BaseName(g.name)) || names.Contains(g.name) || names.Contains(SimuLeanCommands.PathOf(g.transform))).ToList();
            if (targets.Count == 0)
                throw new ArgumentException(all.Count == 0
                    ? $"missing=true: no object of the active scene '{scene.name}' is an instance of a missing prefab: nothing was removed."
                    : $"missing=true: none of {string.Join(", ", names.Select(n => $"'{n}'"))} is an instance of a missing prefab: nothing was removed " +
                      $"(those are: {string.Join(", ", all.Take(SceneIntegrity.MaxNamed).Select(g => $"'{SceneIntegrity.BaseName(g.name)}'").Distinct())}).");
            var notFound = names.Where(n => !targets.Any(g => SceneIntegrity.BaseName(g.name) == n || g.name == n || SimuLeanCommands.PathOf(g.transform) == n)).ToList();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Remove missing prefabs");
            var removed = new List<string>();
            foreach (var g in targets)
            {
                string guid = SceneIntegrity.GuidOf(g);
                removed.Add(SceneIntegrity.BaseName(g.name) + (guid.Length > 0 ? $" (guid {guid})" : ""));
                Undo.DestroyObjectImmediate(g);
            }
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            var warnings = notFound.Select(n => $"'{n}' is no instance of a missing prefab: left as it is.").ToList();
            return new { count = removed.Count, removed, warnings };
        }

        internal static object RemoveOf(string name)
        {
            var go = SimuLeanCommands.FindObject(name);
            if (!SimuLeanCommands.IsPlacedObject(go) && !go.GetComponents<MonoBehaviour>().Any(SimuLeanCommands.IsSimuLean)
                && PrefabUtility.IsPartOfPrefabInstance(go) && PrefabUtility.GetOutermostPrefabInstanceRoot(go) is GameObject root && root != go)
                throw new ArgumentException($"'{go.name}' is part of the prefab instance '{SimuLeanCommands.PathOf(root.transform)}': nothing was " +
                                            "removed — remove that object (simulean_remove object=<its path>), or edit the prefab asset.");
            if ((SimuLeanCommands.IsPlacedPrefab(go) || SceneIntegrity.IsMissingPrefab(go)) && go.scene != EditorSceneManager.GetActiveScene())
                throw new ArgumentException($"'{go.name}' is in the scene '{go.scene.name}', not in the model's (the active scene " +
                                            $"'{EditorSceneManager.GetActiveScene().name}'): nothing was removed.");
            if (SimuLeanCommands.IsPlacedObject(go))
            {
                // decoration (a placed library model, a marker): removed as it is, nothing refers to it in the model; a view
                // piece that framed it (a shot's target, a bank's slots) is named, since placing it again makes a new object
                string what = go.name, at = SimuLeanCommands.PathOf(go.transform);
                var scene = go.scene;
                var pointing = ReferencesTo(new HashSet<GameObject>(go.GetComponentsInChildren<Transform>(true).Select(t => t.gameObject)))
                    .Select(r => $"{r} pointed at '{what}' and now points at nothing: set it again, or move an object with simulean_move " +
                                 "instead of removing and placing it again.").ToList();
                Undo.DestroyObjectImmediate(go);
                EditorSceneManager.MarkSceneDirty(scene);
                return new { removed = what, path = at, decoration = true, warnings = pointing };
            }
            if (!go.GetComponents<MonoBehaviour>().Any(SimuLeanCommands.IsSimuLean))
                throw new ArgumentException($"'{go.name}' is not a SimuLean object (an organiser group, a camera…): " +
                                            "simulean_remove deletes elements, teams, lists, tables, tools and decoration (placed library models, project prefabs, markers) only.");
            var inside = new HashSet<GameObject>(go.GetComponentsInChildren<Transform>(true).Select(t => t.gameObject));
            bool Refers(Object o) => o is GameObject g ? inside.Contains(g) : o is Component c && c != null && inside.Contains(c.gameObject);
            var contained = inside.Where(g => g != go && g.GetComponents<MonoBehaviour>().Any(SimuLeanCommands.IsSimuLean)).Select(g => g.name).ToList();
            string removed = go.name, path = SimuLeanCommands.PathOf(go.transform);

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Remove " + removed);
            var cleared = new List<string>();
            try
            {
                foreach (var mb in Others(inside))
                {
                    var so = new SerializedObject(mb);
                    var hits = new List<string>();
                    var p = so.GetIterator();
                    while (p.Next(true))
                        if (p.propertyType == SerializedPropertyType.ObjectReference && p.objectReferenceValue != null && Refers(p.objectReferenceValue))
                            hits.Add(p.propertyPath);
                    // a network's track with a removed node at an end goes with it (set to none, it was a track to nowhere)
                    var tracks = new SortedSet<int>();
                    if (mb is UnityTransportNetwork)
                        foreach (string h in hits.ToList())
                            if (Regex.Match(h, @"^edges\.Array\.data\[(\d+)\]\.node[AB]$") is Match end && end.Success)
                            {
                                tracks.Add(int.Parse(end.Groups[1].Value));
                                hits.Remove(h);
                            }
                    if (hits.Count == 0 && tracks.Count == 0) continue;
                    // the whole object recorded first: an undo then restores its references after the removed object is back
                    // (recorded by ApplyModifiedProperties, they came back as none)
                    Undo.RegisterCompleteObjectUndo(mb, "Remove " + removed);
                    if (tracks.Count > 0)
                    {
                        var edges = so.FindProperty("edges");
                        foreach (int t in tracks.Reverse())
                        {
                            var e = edges.GetArrayElementAtIndex(t);
                            string End(string f) => e.FindPropertyRelative(f).objectReferenceValue is Object n && n != null ? n.name : "none";
                            cleared.Add($"{mb.gameObject.name}.edges[{t}] ({End("nodeA")} – {End("nodeB")}) removed");
                            edges.DeleteArrayElementAtIndex(t);
                        }
                    }
                    // list entries removed from the last (the indexes before stay valid), single fields set to none
                    foreach (string h in hits.OrderByDescending(h => Regex.Match(h, @"\[(\d+)\]$") is Match x && x.Success ? int.Parse(x.Groups[1].Value) : -1))
                    {
                        var m = Regex.Match(h, @"^(?<list>.+)\.Array\.data\[(?<i>\d+)\]$");
                        if (m.Success)
                        {
                            var list = so.FindProperty(m.Groups["list"].Value);
                            int i = int.Parse(m.Groups["i"].Value);
                            list.GetArrayElementAtIndex(i).objectReferenceValue = null;
                            list.DeleteArrayElementAtIndex(i);
                        }
                        else so.FindProperty(h).objectReferenceValue = null;
                        cleared.Add($"{mb.gameObject.name}.{SimuLeanCommands.Friendly(h)}");
                    }
                    so.ApplyModifiedPropertiesWithoutUndo();
                    // the floor markings drawing the network follow its tracks (as after simulean_set of the network)
                    if (tracks.Count > 0)
                        foreach (var m in UnityCompat.FindAll<UnityNetworkMarkings>())
                            if (m != null && m.isActiveAndEnabled && m.Network == mb) m.Rebuild();
                }
                var warnings = Mentions(removed, inside).Select(m => $"{m} still names '{removed}' in a text: change it, or the model refers to nothing.").ToList();
                Undo.DestroyObjectImmediate(go);
                EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
                return new { removed, path, contained, referencesCleared = cleared, warnings };
            }
            catch
            {
                TeamMemberPreviews.Revert(group);
                throw;
            }
            finally { Undo.CollapseUndoOperations(group); }
        }

        [CliCommand("simulean_move", "Move an element, a team or a tool on the floor with what it holds (a rack its lanes, a team its " +
                                     "members — those with a spawn point or a home node stay there), its height and turn kept: to x / z " +
                                     "(world, metres), or beside another object (near= side= gap= align=, in that object's own frame). " +
                                     "Answers where it stood and stands, its footprint, the footprints it now overlaps (near=: and the " +
                                     "layout's other problems naming it) and, when its place enters a run, the warning 'travel distances " +
                                     "changed': an element a Straight or Grid team walks to (one without a location node), such a team without " +
                                     "a home node (where its members start), a transport node (its tracks' lengths). action=arrange lays " +
                                     "out the whole model (or objects=) from its flow: stages along +X, branches in rows along Z, spacing " +
                                     "from the footprints plus the aisle, teams on the open side of the stations they serve, lists, " +
                                     "downtimes and reactions in a row behind, location nodes with their elements (style, origin, keep, " +
                                     "rotate, preview=true changes nothing); it answers the count, one row per object moved (the first 20; " +
                                     "detail=full all) and the problems left. Undoable as one step.", Tags = new[] { Tag })]
        public static object Move(
            [CliArg("object", "The element, team or tool to move (name or path); not with action=arrange.")] string @object = "",
            [CliArg("x", "World X to move it to (m); with z, or near= instead.")] string x = "",
            [CliArg("z", "World Z to move it to (m).")] string z = "",
            [CliArg("near", "Place it beside this object instead of at x / z (name or path): its footprint on side= of the other's, gap= m clear.")] string near = "",
            [CliArg("rotY", "Turn it to this heading (degrees about the vertical, world): alone it turns in place; with x / z or near= it is turned " +
                            "first (near= then places the turned footprint).")] string rotY = "",
            [CliArg("side", "With near: front, back, left, right, upstream or downstream, in the near object's own frame (front = its −Z, " +
                            "where its front faces; back = +Z; upstream = left = −X; downstream = right = +X).")] string side = "",
            [CliArg("gap", "With near: the clear distance between the two footprints (m; empty = 1, an aisle; 0 = touching; negative = into it).")] string gap = "",
            [CliArg("align", "With near: how it lines up along that side — center (default); upstream / downstream in front or behind; " +
                             "front / back beside an end (upstream, downstream, left, right).")] string align = "",
            [CliArg("action", "arrange = lay out the whole model (or objects=) from its flow; empty = move one object.")] string action = "",
            [CliArg("style", "With action=arrange: line (default), u (the line folds back behind itself after half its stages) or grid " +
                             "(stages in columns, wrapping into bands behind, about √stages columns).")] string style = "",
            [CliArg("origin", "With action=arrange: 'x,z' where the line starts — the first stage's upstream edge, on the main row's axis " +
                              "(empty = where the main row starts now, so arranging twice moves nothing the second time).")] string origin = "",
            [CliArg("aisle", "With action=arrange: the clear gap between footprints (m; empty = 1; 3 for forklifts).")] string aisle = "",
            [CliArg("objects", "With action=arrange: the part arranged 'A;B' (objects, or groups whose objects are arranged; empty = the whole model).")] string objects = "",
            [CliArg("keep", "With action=arrange: objects left where they are 'A;B' (elements, teams, tools, nodes); the columns that would " +
                            "come closer than the aisle move downstream past them.")] string keep = "",
            [CliArg("rotate", "With action=arrange: turn the elements and teams so the flow runs along their own +X (fronts to −Z; a U's " +
                              "return leg turned 180°). Default false: their turns are kept.")] bool rotate = false,
            [CliArg("preview", "With action=arrange: answer the moves and the problems they would leave, and change nothing.")] bool preview = false,
            [CliArg("detail", "With action=arrange: full = every row of the moves (default: the first 20).")] string detail = "")
            => AgentReply.Of(() => MoveCommand(@object, x, z, near, side, gap, align, action, style, origin, aisle, objects, keep, rotate, preview, detail, rotY));

        private static bool Given(string text) => SimuLeanCommands.IsGiven(text);

        // which form of the command, its arguments checked together
        internal static object MoveCommand(string name, string x, string z, string near, string side, string gap, string align, string action,
                                          string style, string origin, string aisle, string objects, string keep, bool rotate, bool preview, string detail,
                                          string rotY = "")
        {
            string act = (action ?? "").Trim().ToLowerInvariant();
            if (act.Length > 0 && act != "arrange")
                throw new ArgumentException($"action: '{action}' is not arrange (empty = move one object).");
            var nearArgs = new[] { ("side", side), ("gap", gap), ("align", align) }.Where(a => Given(a.Item2)).Select(a => a.Item1).ToList();
            if (act == "arrange")
            {
                var single = new[] { ("object", name), ("x", x), ("z", z), ("near", near), ("rotY", rotY) }.Where(a => Given(a.Item2)).Select(a => a.Item1).Concat(nearArgs).ToList();
                if (single.Count > 0)
                    throw new ArgumentException($"action=arrange lays out the model (objects= a part of it, keep= what stays): it takes no {string.Join(" / ", single)} — " +
                                                "move one object without action.");
                string d = (detail ?? "").Trim().ToLowerInvariant();
                if (d.Length > 0 && d != "full" && d != "compact") throw new ArgumentException($"detail: '{detail}' is not full or compact.");
                return LayoutArrange.Arrange(objects, keep, style, origin, aisle, rotate, preview, d == "full");
            }
            var arrangeArgs = new[] { ("style", style), ("origin", origin), ("aisle", aisle), ("objects", objects), ("keep", keep), ("detail", detail) }
                .Where(a => Given(a.Item2)).Select(a => a.Item1).ToList();
            if (rotate) arrangeArgs.Add("rotate");
            if (preview) arrangeArgs.Add("preview");
            if (arrangeArgs.Count > 0)
                throw new ArgumentException($"{string.Join(" / ", arrangeArgs)}: taken with action=arrange only (it lays out the whole model); " +
                                            "one object moves with object= and x / z or near=.");
            if (!Given(name)) throw new ArgumentException("Name the object to move (object=…), or lay out the whole model with action=arrange.");
            float? turn = Given(rotY) ? LayoutArrange.Number(rotY, "rotY") : (float?)null;
            if (Given(near))
            {
                if (Given(x) || Given(z)) throw new ArgumentException("x / z or near=, not both: near= places it beside another object.");
                if (turn.HasValue) TurnOf(name, turn.Value);
                return MoveNearOf(name, near, side, gap, align);
            }
            if (turn.HasValue && !Given(x) && !Given(z) && nearArgs.Count == 0)
            {
                var g = SimuLeanCommands.FindObject(name);
                TurnOf(name, turn.Value);
                return MoveOf(name, g.transform.position.x, g.transform.position.z);
            }
            if (turn.HasValue) TurnOf(name, turn.Value);
            if (nearArgs.Count > 0)
                throw new ArgumentException($"{string.Join(" / ", nearArgs)} place it beside another object: give near=<object> too (or x and z).");
            if (!Given(x) || !Given(z)) throw new ArgumentException("Give x and z (world metres), or near=<object> side=… to place it beside another object.");
            return MoveOf(name, LayoutArrange.Number(x, "x"), LayoutArrange.Number(z, "z"));
        }

        /// <summary>Moves <paramref name="name"/> beside <paramref name="near"/> (<see cref="LayoutArrange.Beside"/>; also
        /// <c>simulean_apply</c>'s <c>move</c> with <c>near</c>): the answer of <see cref="MoveOf"/>, where it went in words, and the
        /// layout's other problems naming it.</summary>
        internal static Dictionary<string, object> MoveNearOf(string name, string near, string side, string gap, string align)
        {
            var go = SimuLeanCommands.FindObject(name);
            var other = SimuLeanCommands.FindObject(near);
            if (other == go) throw new ArgumentException($"near: '{near}' is the object moved itself.");
            if (other.transform.IsChildOf(go.transform)) throw new ArgumentException($"near: '{other.name}' is inside '{go.name}' and would move with it.");
            var s = LayoutArrange.ParseSide(side);
            int al = LayoutArrange.ParseAlign(align, s);
            float g = Given(gap) ? LayoutArrange.Number(gap, "gap") : LayoutArrange.DefaultGap;
            TeamMemberPreviews.EnsureAll();
            var at = LayoutArrange.Beside(go, other, s, g, al);
            var moved = MoveOf(SimuLeanCommands.PathOf(go.transform), at.x, at.y);
            // where it went, in words, beside the coordinates
            var answer = new Dictionary<string, object>();
            foreach (var kv in moved)
            {
                answer[kv.Key] = kv.Value;
                if (kv.Key == "at") answer["near"] = LayoutArrange.Said(s, g, al, other.name);
            }
            var problems = LayoutArrange.ProblemsOf(go.scene, new[] { go.name }, LayoutCheck.DefaultAisle, LayoutCheck.ProblemKind.Overlap);
            if (problems.Count > 0) answer["problems"] = problems;
            return answer;
        }

        // turns an object to a world heading about Y, its tilt kept (its own undo step, the move's follows)
        private static void TurnOf(string name, float yaw)
        {
            var go = SimuLeanCommands.FindObject(name);
            if (!go.GetComponents<MonoBehaviour>().Any(SimuLeanCommands.IsSimuLean) && !SimuLeanCommands.IsPlacedObject(go))
                throw new ArgumentException($"'{go.name}' is not a SimuLean object nor decoration: simulean_move turns elements, teams, tools and decoration only.");
            if (float.IsNaN(yaw) || float.IsInfinity(yaw)) throw new ArgumentException($"rotY: {yaw} is not a heading in degrees.");
            Undo.RecordObject(go.transform, "Turn " + go.name);
            var e = go.transform.eulerAngles;
            go.transform.rotation = Quaternion.Euler(e.x, yaw, e.z);
            EditorSceneManager.MarkSceneDirty(go.scene);
        }

        internal static Dictionary<string, object> MoveOf(string name, float x, float z)
        {
            var go = SimuLeanCommands.FindObject(name);
            if (!go.GetComponents<MonoBehaviour>().Any(SimuLeanCommands.IsSimuLean) && !SimuLeanCommands.IsPlacedObject(go))
                throw new ArgumentException($"'{go.name}' is not a SimuLean object (an organiser group, a camera…): " +
                                            "simulean_move moves elements, teams, tools and decoration (placed library models, project prefabs, markers) only.");
            if (float.IsNaN(x) || float.IsInfinity(x) || float.IsNaN(z) || float.IsInfinity(z))
                throw new ArgumentException($"x / z: {x} / {z} — give a place on the floor in metres.");
            // the track lengths as they were, to say how much they change
            var nodes = new HashSet<UnityTransportNode>(go.GetComponentsInChildren<UnityTransportNode>(true));
            var before = TravelEffects.TrackLengths(only: nodes);
            var from = go.transform.position;
            Undo.IncrementCurrentGroup();                       // its own undo step (a simulean_apply collapses its steps)
            Undo.SetCurrentGroupName("Move " + go.name);
            Undo.RecordObject(go.transform, "Move " + go.name);
            go.transform.position = new Vector3(x, from.y, z);
            EditorSceneManager.MarkSceneDirty(go.scene);
            var overlaps = ModelLayout.Overlaps(null, new[] { go.name }, go.scene);
            var warnings = new List<string>();
            var notes = new List<string>();
            TravelEffects.Describe(new[] { go }, before, TravelEffects.TrackLengths(only: nodes), warnings, notes, one: true);
            var answer = new Dictionary<string, object>
            {
                ["moved"] = go.name,
                ["from"] = new[] { (float)Math.Round(from.x, 2), (float)Math.Round(from.z, 2) },
                ["at"] = new[] { (float)Math.Round(x, 2), (float)Math.Round(z, 2) },
                ["rotY"] = (float)Math.Round(go.transform.eulerAngles.y, 1),
                ["size"] = ModelLayout.SizeOf(go),
                ["overlaps"] = overlaps,
            };
            if (notes.Count > 0) answer["note"] = string.Join(" ", notes);
            answer["warnings"] = warnings;
            return answer;
        }

        [CliCommand("simulean_rename","Rename a SimuLean object (its GameObject name, and the team / list / table name it carries): the " +
                                       "new name must be free; texts that name the old one (expressions, queries, specs) are warned, not " +
                                       "changed. Undoable.", Tags = new[] { Tag })]
        public static object Rename(
            [CliArg("object", "The object (name or path).", Required = true)] string @object,
            [CliArg("newName", "The new name.", Required = true)] string newName)
            => AgentReply.Of(() => RenameOf(@object, newName));

        internal static object RenameOf(string target, string name)
        {
            var go = SimuLeanCommands.FindObject(target);
            bool decoration = SimuLeanCommands.IsPlacedObject(go);
            if (!go.GetComponents<MonoBehaviour>().Any(SimuLeanCommands.IsSimuLean) && !decoration)
                throw new ArgumentException($"'{go.name}' is not a SimuLean object nor decoration (a placed library model or project prefab, a marker).");
            name = (name ?? "").Trim();
            if (name == go.name) throw new ArgumentException($"'{go.name}' already has that name.");
            if (!decoration) SimuLeanCommands.EnsureFreeName(name, go);
            else if (string.IsNullOrEmpty(name) || name.Contains('/')) throw new ArgumentException($"'{name}': a name, without '/'.");
            string old = go.name;
            var warnings = new List<string>();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.RegisterCompleteObjectUndo(go, "Rename " + old);
            go.name = name;
            // a name of its own that differs from the GameObject's would keep the old one in the model
            if (go.GetComponent<UnityResourceTeam>() is UnityResourceTeam team)
            {
                if (!string.IsNullOrEmpty(team.teamName)) { Undo.RegisterCompleteObjectUndo(team, "Rename " + old); team.teamName = name; }
                if (team.members.Count > 0)
                    warnings.Add($"Its members keep their names ({string.Join(", ", team.members.Take(3).Select(m => m.name))}{(team.members.Count > 3 ? ", …" : "")}).");
            }
            if (go.GetComponent<UnitySimList>() is UnitySimList list && !string.IsNullOrEmpty(list.listName)) { Undo.RegisterCompleteObjectUndo(list, "Rename " + old); list.listName = name; }
            if (go.GetComponent<UnityDataTable>() is UnityDataTable table && !string.IsNullOrWhiteSpace(table.tableName)) { Undo.RegisterCompleteObjectUndo(table, "Rename " + old); table.tableName = name; }
            warnings.AddRange(Mentions(old, null).Select(m => $"{m} still names '{old}' in a text: change it to '{name}'."));
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(go.scene);
            return new { from = old, to = name, path = SimuLeanCommands.PathOf(go.transform), warnings };
        }

        // the SimuLean components of the open scenes outside the removed object
        /// <summary>The object fields of the other SimuLean components that point into <paramref name="inside"/>: "Object.field".</summary>
        private static List<string> ReferencesTo(HashSet<GameObject> inside)
        {
            var found = new List<string>();
            foreach (var mb in Others(inside))
            {
                var p = new SerializedObject(mb).GetIterator();
                while (p.Next(true))
                    if (p.propertyType == SerializedPropertyType.ObjectReference && p.objectReferenceValue is Object o && o != null &&
                        (o is GameObject g ? inside.Contains(g) : o is Component c && inside.Contains(c.gameObject)))
                        found.Add($"{mb.gameObject.name}.{SimuLeanCommands.Friendly(p.propertyPath)}");
            }
            return found;
        }

        private static IEnumerable<MonoBehaviour> Others(HashSet<GameObject> inside)
            => UnityCompat.FindAll<MonoBehaviour>(true).Where(mb => mb != null && SimuLeanCommands.IsSimuLean(mb) && mb.gameObject.scene.IsValid()
                                                                    && !EditorUtility.IsPersistent(mb) && (inside == null || !inside.Contains(mb.gameObject)));

        /// <summary>The text fields (expressions, queries, specs) that name <paramref name="name"/> as a word: "Object.field".</summary>
        private static List<string> Mentions(string name, HashSet<GameObject> inside)
        {
            var word = new Regex(@"(?<![\w])" + Regex.Escape(name) + @"(?![\w])");
            var found = new List<string>();
            foreach (var mb in Others(inside))
            {
                var p = new SerializedObject(mb).GetIterator();
                while (p.Next(true))
                    if (p.propertyType == SerializedPropertyType.String && !string.IsNullOrEmpty(p.stringValue) && word.IsMatch(p.stringValue)
                        && !(p.propertyPath == "m_Name"))
                        found.Add($"{mb.gameObject.name}.{SimuLeanCommands.Friendly(p.propertyPath)}");
            }
            return found.Distinct().ToList();
        }

    }
}
