using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Building in bulk through the MCP, without <c>eval</c> loops or one <c>simulean_set</c> call per field.
    /// <c>simulean_apply</c> runs a list of edits in one call (all or nothing, one undo step), <c>simulean_repeat</c> copies
    /// a group of objects N times with its inner connections, <c>simulean_invoke</c> runs a component action marked for
    /// agents (<see cref="SimuLeanActionAttribute"/>) or a context-menu action.
    /// </summary>
    public static partial class SimuLeanCommands
    {
        [CliCommand("simulean_apply", "Run a list of edits in one call, all or nothing (one undo step). Every operation is tried: on " +
                                      "errors nothing is changed and the answer names every bad operation (a later one may fail because " +
                                      "of an earlier one). validateOnly=true checks the list the same way and changes nothing. JSON array " +
                                      "of {\"op\": …}: add (type name x y z parent), set (object key value; or object key remove=true: list items taken out, as simulean_set), connect (from to; two transport nodes: oneWay=true for a track one way) / disconnect (from to), " +
                                      "reorder (object next), remove (object), rename (object newName), move (object x z, or object near side gap " +
                                      "align: as simulean_move, beside another object without coordinates; rotY turns it), " +
                                      "add_team (name members travel kind x y z parent; without x / y / z it is placed once the whole list is " +
                                      "applied, in front of the model, so it does not stand on an element the list adds later), invoke (object " +
                                      "action; not run by validateOnly), place_model (asset name x y z rotY scale parent near side gap align count step along box " +
                                      "colour hiddenParts: as simulean_place_model), load_table (object file sheet readAtRun: as simulean_load_table), repeat (group count offset names = a pattern with {i}, connectFrom connectTo), " +
                                      "each (many alike from a table: rows = a CSV file or a list of objects, or count; let = names worked out per row; do = the " +
                                      "operations of one row — a let may join a list into one text: {\"rows\" or \"count\", \"text\", \"when\", \"join\": \" + \"} —, with holes ${column}, ${i|00}, ${c < 5 ? 6 : 58} in any text, and \"when\" = only the rows " +
                                      "where it holds; save = keep the template with the model; validateOnly shows the first row written out). " +
                                      "add, add_team and set take \"set\": {key: value, …}, several fields at once; a list of objects such as a " +
                                      "reaction's actions is given whole.", Tags = new[] { Tag })]
        public static object Apply(
            [CliArg("operations", "JSON array, e.g. [{\"op\":\"add\",\"type\":\"UnityQueue\",\"name\":\"Q1\",\"x\":2}, " +
                                  "{\"op\":\"set\",\"object\":\"Q1\",\"key\":\"capacity\",\"value\":5}, {\"op\":\"connect\",\"from\":\"Src\",\"to\":\"Q1\"}].",
                    Required = true)] string operations,
            [CliArg("validateOnly", "Check every operation (each one tried, then all undone) and report all the bad ones; the scene is not changed.")] bool validateOnly = false,
            [CliArg("detail", "summary (default: the count per kind of operation, the objects created — their names as placed —, the racks rebuilt and every warning) or full (one result per operation).")] string detail = "summary")
            => AgentReply.Of(() => ApplyOf(operations, validateOnly, detail));

        /// <summary>A list of edits as the commands take it: a JSON array, its texts as they are written.</summary>
        internal static JArray ReadOperations(string operations)
        {
            // a text that looks like a date stays the text it is
            try { return Newtonsoft.Json.JsonConvert.DeserializeObject<JArray>(operations ?? "", new Newtonsoft.Json.JsonSerializerSettings { DateParseHandling = Newtonsoft.Json.DateParseHandling.None }) ?? throw new Newtonsoft.Json.JsonException("empty"); }
            catch (Newtonsoft.Json.JsonException e)
            { throw new ArgumentException($"operations: not a JSON array ({e.Message}). Expected e.g. [{{\"op\": \"connect\", \"from\": \"A\", \"to\": \"B\"}}]."); }
        }

        /// <param name="stood">For a layout's edits: filled with where each operation left the object it moved or added (null: none).</param>
        /// <param name="joined">For a layout: filled with what is said of the copies that joined a downtime, to be asked once the whole
        /// layout stands (null: said here).</param>
        internal static object ApplyOf(string operations, bool validateOnly = false, string detail = "summary", List<Vector3?> stood = null, List<Func<string>> joined = null, List<string> added = null)
        {
            if (!string.IsNullOrWhiteSpace(detail) && !string.Equals(detail.Trim(), "full", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(detail.Trim(), "summary", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"detail: '{detail}' is not summary or full.");
            var ops = ReadOperations(operations);
            // templates, several fields and whole lists as the plain operations they stand for; nothing has run yet
            string scenePath = EditorSceneManager.GetActiveScene().path;
            var plain = EditTemplates.Expand(ops, ModelFolders(scenePath));
            string keptIn = plain.Uses.Any(u => u.Save != null) ? TemplateRecords.FolderOf(scenePath) : null;
            var edits = plain.Edits;
            ops = new JArray(edits.Select(e => e.Operation));
            // a layout's own edits before the ones given now, which keep the places the caller wrote them in
            int kept = added == null ? 0 : edits.Count - added.Count;
            for (int k = 0; kept > 0 && k < edits.Count; k++) edits[k].Label = k < kept ? $"the layout's operation {k + 1}" : added[k - kept];
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            using var index = new SceneNameIndex();
            var before = SceneObjects();   // what stood before the list: anything else goes when it is undone
            var leftBehind = TravelEffects.LeftBehind(EditorSceneManager.GetActiveScene());
            var done = new List<JObject>();
            var failures = new List<string>();
            var failed = new HashSet<int>();
            // a template's mistake is in every row: told once, with how many more rows have it
            var repeated = new Dictionary<string, (int at, int more)>(StringComparer.Ordinal);
            var session = new EditSession();
            var rebuilt = new List<string>();
            // the names this list creates, and where: a set naming one of them before it is created fails with "No object"
            var createdAt = new Dictionary<string, int>(StringComparer.Ordinal);
            // the teams added without a position: placed once the whole list stands (a team added first took a spot an
            // element of the list was given later)
            var teamsToPlace = new List<string>();
            for (int k = 0; k < ops.Count; k++)
                if (ops[k] is JObject c && ((string)c["op"] ?? "").ToLowerInvariant() is string ck
                    && (ck == "add" || ck == "add_team" || ck == "rename") && (string)(ck == "rename" ? c["newName"] : c["name"]) is string cn
                    && !createdAt.ContainsKey(cn))
                    createdAt[cn] = k;
            // every operation is tried (one bad operation does not make the caller resend the whole list)
            for (int i = 0; i < ops.Count; i++)
            {
                string kind = "?";
                // the fields of an object that was not added: its own error says it
                if (edits[i].Of >= 0 && failed.Contains(edits[i].Of)) { failed.Add(i); continue; }
                try
                {
                    if (!(ops[i] is JObject op)) throw new ArgumentException("not an object.");
                    kind = Text(op, "op", i).ToLowerInvariant();
                    if (validateOnly && kind == "invoke")
                    {
                        FindObject(Text(op, "object", i)); Text(op, "action", i);
                        done.Add(new JObject { ["op"] = kind, ["note"] = "not run (validateOnly)" });
                        continue;
                    }
                    // a lane set after a layout set of the same rack: the lanes of that layout first (else the lane is not there yet)
                    if (kind == "set" && Text(op, "key", i).StartsWith("lanes", StringComparison.Ordinal)
                        && FindObject(Text(op, "object", i)).GetComponent<UnityStorageRack>() is UnityStorageRack laneRack
                        && session.TakeRebuild(laneRack))
                        rebuilt.Add($"{laneRack.name}: {RebuildRack(laneRack)}");
                    JObject result;
                    // a set changes fields; everything else may add, remove or rename an object, also when it fails half-way
                    try { result = RunOperation(kind, op, i, session); }
                    finally { if (kind != "set" && kind != "move") index.Changed(); }
                    if (kind == "set" && result["rebuilt"] != null && result["rebuilt"].Type != JTokenType.Null) index.Changed();
                    done.Add(Brief(kind, result));
                    if (stood != null)
                        stood.Add((string)(kind == "move" ? op["object"] : kind == "add" ? result["name"] : kind == "add_team" ? result["team"] : null) is string at
                                  ? FindWhole(at).transform.position : (Vector3?)null);
                    if (kind == "set") session.Edited(FindObject(Text(op, "object", i)).name);
                    if (kind == "add_team" && result["placedAt"] != null && result["placedAt"].Type == JTokenType.String && result["team"] != null)
                        teamsToPlace.Add((string)result["team"]);
                }
                catch (Exception e)
                {
                    var inner = e is TargetInvocationException t && t.InnerException != null ? t.InnerException : e;
                    failed.Add(i);
                    string own = $"operation {i + 1}: ", said = inner.Message.StartsWith(own, StringComparison.Ordinal) ? inner.Message.Substring(own.Length) : inner.Message;
                    done.Add(new JObject { ["op"] = kind, ["error"] = said });
                    string place = edits[i].Place;
                    if (place != null && repeated.TryGetValue(place, out var seen)) { repeated[place] = (seen.at, seen.more + 1); continue; }
                    if (place != null) repeated[place] = (failures.Count, 0);
                    failures.Add($"{edits[i].Label} ({kind}{(ops[i] is JObject o ? Describe(o) : "")}): {said}" + LaterCreation(said, i, createdAt, edits));
                }
            }
            // racks whose layout changed: their lanes rebuilt once, only when the list is kept
            var racks = session.RacksToRebuild;
            if (failures.Count == 0 && !validateOnly)
            {
                foreach (var rack in racks) rebuilt.Add($"{rack.name}: {RebuildRack(rack)}");
                rebuilt.AddRange(session.DrawKept().Select(n => $"{n}: drawn again"));
            }
            // panel lines whose size or stations changed: made again once
            if (failures.Count == 0 && !validateOnly)
                foreach (var line in session.PanelLinesToRebuild)
                {
                    Naval.PanelLineBuilder.Build(line);
                    rebuilt.Add($"{line.name}: panel line of {line.stations.Count} stations");
                }
            var teamsPlaced = new SortedDictionary<string, float[]>(StringComparer.Ordinal);
            if (failures.Count == 0 && !validateOnly)
                foreach (string t in teamsToPlace)
                {
                    var team = GameObject.Find(t)?.GetComponent<UnityResourceTeam>()
                               ?? UnityCompat.FindAll<UnityResourceTeam>().FirstOrDefault(x => x != null && x.name == t);
                    if (team == null) continue;   // removed or renamed further on in the list
                    var spot = ModelLayout.FreeSpotForTeam(team);
                    Undo.RecordObject(team.transform, "Place " + t);
                    team.transform.position = spot;
                    teamsPlaced[t] = new[] { spot.x, spot.z };
                    if (stood != null) stood[done.FindIndex(d => (string)d["op"] == "add_team" && (string)d["team"] == t)] = spot;
                }
            // a label read that nothing sets, once the whole list is applied
            var labelWarnings = failures.Count == 0 ? LabelWarnings(session.EditedObjects) : new List<string>();
            // rule parameter lists that change nothing, once the whole list is applied
            var ruleWarnings = session.RuleWarnings();
            if (failures.Count == 0)
            {
                labelWarnings.AddRange(ruleWarnings);
                labelWarnings.AddRange(session.ReadWarnings());
                labelWarnings.AddRange(session.Later.SelectMany(told => told()).Distinct());
                if (joined != null) joined.AddRange(session.Joined);
                else labelWarnings.AddRange(Told(session.Joined));
                if (SimuLeanEditCommands.OtherNumbers(session.Renamed.Where(r => before.Contains(r.Key))) is string numbers) labelWarnings.Add(numbers);
            }
            // what a move says it leaves behind, a later operation may correct: said once the whole list is applied
            if (failures.Count == 0)
            {
                foreach (var d in done)
                    if (d["warnings"] is JArray said)
                    {
                        foreach (var x in said.Where(x => TravelEffects.SaysLeftBehind((string)x)).ToList()) x.Remove();
                        if (said.Count == 0) d.Remove("warnings");
                    }
                labelWarnings.AddRange(leftBehind());
            }
            if (failures.Count > 0 || validateOnly)
            {
                TeamMemberPreviews.Revert(group);
                RemoveCreatedSince(before, CreatedNames(ops));
                session.DrawUndone();
            }
            foreach (var (at, more) in repeated.Values) if (more > 0) failures[at] += $" (and in {more} more row{(more == 1 ? "" : "s")})";
            if (failures.Count > 0)
                throw new ArgumentException($"{failed.Count(k => edits[k].Of < 0 || !failed.Contains(edits[k].Of))} of {ops.Count} operation(s){(kept > 0 ? $" (the layout's {kept} and the {added.Count} given)" : "")} failed — nothing was changed: " + string.Join(" | ", failures) +
                                            (failures.Count > 1 ? " (a later operation may fail because an earlier one did)." : ""));
            // the answer: a summary (134 result lines for 134 operations), each result with detail=full
            bool full = string.Equals((detail ?? "").Trim(), "full", StringComparison.OrdinalIgnoreCase);
            var warnings = new List<string>(plain.Warnings);
            warnings.AddRange(labelWarnings);
            var created = new List<string>();
            var moved = new List<string>();
            var placed = new SortedDictionary<string, JArray>(StringComparer.Ordinal);   // tools placed beside the model
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var j in done)
            {
                string kind = (string)j["op"] ?? "?";
                counts[kind] = counts.TryGetValue(kind, out int n) ? n + 1 : 1;
                // add answers its object's 'name', add_team its 'team'
                if ((kind == "add" || kind == "add_team") && (j["name"] ?? j["team"]) != null) created.Add((string)(j["name"] ?? j["team"]));
                if (kind == "move" && j["moved"] != null && !moved.Contains((string)j["moved"])) moved.Add((string)j["moved"]);
                if (kind == "add" && j["name"] != null && j["placedAt"] is JArray at) placed[(string)j["name"]] = at;
                if (j["warnings"] is JArray w)
                    foreach (var x in w) if (x.Type == JTokenType.String && !warnings.Contains((string)x)) warnings.Add((string)x);
            }
            var renamedInTexts = done.SelectMany(j => j["renamedInTexts"] as JArray ?? new JArray()).Select(x => (string)x).ToList();
            if (stood == null && plain.Uses.Count == 0 && ops.Count >= ManyAlike && SameForm(ops) is int alike && alike >= ManyAlike)
                warnings.Add($"{alike} of the {ops.Count} operations have the same form: one each with a table writes them once (op 'each').");
            var templates = plain.Uses.Count == 0 ? null : plain.Uses.Select(u => TemplateAnswer(u, edits, validateOnly)).ToList();
            if (validateOnly)
                return full ? (object)new { valid = true, @checked = ops.Count, results = done, templates, warnings, note = "validateOnly: nothing was changed." }
                            : new { valid = true, @checked = ops.Count, operations = counts, templates, warnings, note = "validateOnly: nothing was changed." };
            Undo.CollapseUndoOperations(group);
            Undo.SetCurrentGroupName($"SimuLean: {ops.Count} edits");
            for (int k = 0; k < plain.Uses.Count; k++)
                if (plain.Uses[k].Save != null) Keep(plain.Uses[k], templates[k], keptIn, warnings);
            // the footprints of the objects created and those that overlap one of them (neighbours placed 2 m apart
            // when a queue is 3 m wide)
            var sizes = new SortedDictionary<string, float[]>(StringComparer.Ordinal);
            bool measured = full || created.Count <= MaxSizes;
            if (!measured) warnings.Add($"The sizes of the {created.Count} objects are left out (detail=full gives them).");
            foreach (string n in measured ? created : new List<string>())
            {
                var go = GameObject.Find(n) ?? ModelLayout.Elements().FirstOrDefault(e => e.name == n);
                var size = go != null ? ModelLayout.SizeOf(go) : null;
                if (size != null) sizes[n] = size;
            }
            // the objects created or moved: the footprints they overlap, once the whole list stands
            var involved = created.Concat(moved).Distinct().ToList();
            // a group stands where its parts do; what they overlap of one another is as its preset placed them
            var wholes = moved.Count == 0 ? new List<GameObject>() : UnityCompat.FindAll<PresetGroup>(true).Select(g => g.gameObject).Where(g => moved.Contains(g.name)).ToList();
            involved = involved.Concat(wholes.SelectMany(g => PartsOf(g).Select(p => p.name))).Distinct().ToList();
            var overlaps = involved.Count > 0 ? ModelLayout.Overlaps(null, involved, wholes: wholes) : new List<string>();
            object placedNote = placed.Count == 0 ? null : new { at = placed, note = "no position given: beside the model, in a row behind it (+Z); their place does not change a run" };
            object teamsNote = teamsPlaced.Count == 0 ? null
                : new { at = teamsPlaced, note = "no position given: in front of the model (−Z), once the whole list stood; a Straight team without a " +
                                                 "home node starts its walks there (simulean_move moves it)" };
            if (full) return new { applied = ops.Count, results = done, templates, rebuilt, sizes, placed = placedNote, teamsPlaced = teamsNote, overlaps, warnings };
            return new { applied = ops.Count, operations = counts, templates, created, sizes, placed = placedNote, teamsPlaced = teamsNote, overlaps, rebuilt, renamedInTexts, warnings };
        }

        // from this many operations of one form, the answer names the each
        private const int ManyAlike = 40;

        // how many operations are one of another with other numbers: the largest group
        private static int SameForm(JArray ops)
            => ops.GroupBy(o => System.Text.RegularExpressions.Regex.Replace(o.ToString(Newtonsoft.Json.Formatting.None), @"-?\d+(\.\d+)?", "#")).Max(g => g.Count());

        // more objects than this and a summary leaves their sizes out
        private const int MaxSizes = 60;

        // where a template's table is looked for first: beside the scene, and in an example's own folder
        private static string[] ModelFolders(string scenePath)
        {
            if (string.IsNullOrEmpty(scenePath)) return new string[0];
            string dir = System.IO.Path.GetDirectoryName(scenePath);
            return new[] { dir, System.IO.Path.Combine(dir, System.IO.Path.GetFileNameWithoutExtension(scenePath)) };
        }

        // what a template gave; before it is applied, its first row written out in full
        private static JObject TemplateAnswer(EditTemplates.Use use, List<EditTemplates.Edit> edits, bool firstRow)
        {
            var given = edits.Skip(use.First).Take(use.Count).Select(e => ((string)(e.Operation["op"] as JValue) ?? "").ToLowerInvariant()).ToList();
            var a = new JObject
            {
                ["operation"] = use.Operation, ["rows"] = use.Rows, ["operations"] = use.Count,
                ["objects"] = given.Count(k => k == "add" || k == "add_team"), ["fields"] = given.Count(k => k == "set"),
                ["connections"] = given.Count(k => k == "connect"),
            };
            if (firstRow) a["firstRow"] = new JArray(edits.Skip(use.First).Take(use.FirstRowCount).Select(e => e.Operation.DeepClone()));
            return a;
        }

        // the edits stand whether or not the file can be written
        private static void Keep(EditTemplates.Use use, JObject answer, string folder, List<string> warnings)
        {
            var made = new JObject { ["made"] = DateTime.Now.ToString(SimuLeanModelCard.DateFormat, CultureInfo.InvariantCulture) };
            foreach (string k in new[] { "rows", "objects", "fields", "connections" }) made[k] = answer[k];
            try
            {
                bool replaced = TemplateRecords.Write(folder, use.Save, use.Written, use.Tables, made);
                answer["saved"] = $"{folder}/{use.Save}.json";
                if (replaced) warnings.Add($"The template '{use.Save}' kept with the model was replaced by this one.");
            }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException)
            { warnings.Add($"The template '{use.Save}' was applied but not kept with the model: {e.Message}"); }
        }

        // the saved objects of the open scenes (generated, never-saved ones are a view's: not the list's)
        private static HashSet<GameObject> SceneObjects()
        {
            var all = new HashSet<GameObject>();
            foreach (var t in UnityCompat.FindAll<Transform>(true))
                if (t != null && (t.gameObject.hideFlags & HideFlags.DontSave) == 0) all.Add(t.gameObject);
            return all;
        }

        // the names the list's add operations may give what they create (their name, else their type: a preset's name)
        private static HashSet<string> CreatedNames(JArray ops)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in ops)
                if (t is JObject o && string.Equals((string)o["op"], "add", StringComparison.OrdinalIgnoreCase))
                {
                    if ((string)o["name"] is string n && n.Length > 0) names.Add(n);
                    if ((string)o["type"] is string ty && ty.Length > 0) names.Add(ty);
                }
            return names;
        }

        // all or nothing: an object the list created that its undo did not take back (a preset whose own steps were recorded
        // before its creation came back at the scene root) is removed — the topmost new one of each branch, only one named
        // as the list's add operations name what they create (an object an undo restored is never touched)
        private static void RemoveCreatedSince(HashSet<GameObject> before, HashSet<string> names)
        {
            var extra = new List<GameObject>();
            foreach (var go in SceneObjects())
                if (!before.Contains(go) && names.Contains(go.name)
                    && (go.transform.parent == null || before.Contains(go.transform.parent.gameObject)))
                    extra.Add(go);
            foreach (var go in extra) if (go != null) UnityEngine.Object.DestroyImmediate(go);
        }

        // each operation answers as its command does (AgentReply: its own errors / warnings logged); a set belongs to the session
        private static JObject RunOperation(string kind, JObject op, int i, EditSession session)
        {
            RefuseUnknownKeys(kind, op, i);
            switch (kind)
            {
                case "add":
                    return AgentReply.Run(() => AddElementOf(Text(op, "type", i), Opt(op, "name"), Num(op, "x"), Num(op, "y"), Num(op, "z"), Opt(op, "parent"),
                                                             Opt(op, "itemView"), Opt(op, "route"), Num(op, "laneWidth"), PlaceGiven(op)));
                case "set":
                    if (Opt(op, "remove") == "true")
                    {
                        if (op["value"] != null) throw new ArgumentException($"operation {i + 1}: remove takes items out of a list: give no \"value\".");
                        return AgentReply.Run(() => RemoveItemsOf(Text(op, "object", i), Text(op, "key", i), session));
                    }
                    if (op["remove"] != null && Opt(op, "remove") != "false")
                        throw new ArgumentException($"operation {i + 1}: \"remove\" = '{Opt(op, "remove")}' is not true or false.");
                    return AgentReply.Run(() => SetOf(Text(op, "object", i), Text(op, "key", i), Text(op, "value", i), session));
                case "connect": return AgentReply.Run(() => ConnectOf(Text(op, "from", i), Text(op, "to", i), Opt(op, "piece"), Num(op, "laneWidth"), Flag(op, "oneWay", i)));
                case "place_model":
                    return AgentReply.Run(() => PlaceModelOf(Text(op, "asset", i), Opt(op, "name"), Num(op, "x"), Num(op, "y"), Num(op, "z"), Num(op, "rotY"),
                                                             op["scale"] != null ? Num(op, "scale") : 1, Opt(op, "parent"), Opt(op, "near"), Opt(op, "side"),
                                                             Opt(op, "gap"), Opt(op, "align"), op["count"] != null ? (int)op["count"] : 1, Opt(op, "step"),
                                                             "", Opt(op, "along"), Opt(op, "box"), Opt(op, "colour"), Opt(op, "hiddenParts")));
                case "load_table":
                    return AgentReply.Run(() => LoadTableOf(Text(op, "object", i), Text(op, "file", i), Opt(op, "sheet"), Flag(op, "readAtRun", i)));
                case "disconnect": return AgentReply.Run(() => SimuLeanEditCommands.DisconnectOf(Text(op, "from", i), Text(op, "to", i)));
                case "reorder": return AgentReply.Run(() => SimuLeanEditCommands.ReorderOf(Text(op, "object", i), Text(op, "next", i)));
                case "remove": return AgentReply.Run(() => SimuLeanEditCommands.RemoveOf(Text(op, "object", i), session));
                case "rename": return AgentReply.Run(() => SimuLeanEditCommands.RenameOf(Text(op, "object", i), Text(op, "newName", i), session));
                case "add_team":
                    return AgentReply.Run(() => AddTeamOf(Text(op, "name", i), op["members"] != null ? (int)op["members"] : 1, Opt(op, "travel"),
                                                          Num(op, "x"), Num(op, "y"), Num(op, "z"), Opt(op, "parent"), Opt(op, "kind"), PlaceGiven(op)));
                case "move": return AgentReply.Run(() => MoveOperation(op, i));
                case "invoke": return AgentReply.Run(() => InvokeOf(Text(op, "object", i), Text(op, "action", i)));
                case "repeat":
                    return AgentReply.Run(() => RepeatOf(Text(op, "group", i), op["count"] != null ? (int)op["count"] : 1, Opt(op, "offset"), Opt(op, "names"),
                                                         Opt(op, "connectFrom"), Opt(op, "connectTo"), session));
            }
            throw new ArgumentException($"'{kind}' is not add, set, connect, disconnect, reorder, remove, rename, move, add_team, place_model, load_table, invoke, repeat or each.");
        }

        // what each operation takes (a move checks its own); "set" and "when" are written out before
        private static readonly Dictionary<string, string[]> OperationKeys = new Dictionary<string, string[]>
        {
            ["add"] = new[] { "type", "name", "x", "y", "z", "parent", "itemView", "route", "laneWidth", "set" },
            ["set"] = new[] { "object", "key", "value", "remove", "set" },
            ["connect"] = new[] { "from", "to", "piece", "laneWidth", "oneWay" },
            ["disconnect"] = new[] { "from", "to" },
            ["reorder"] = new[] { "object", "next" },
            ["remove"] = new[] { "object" },
            ["rename"] = new[] { "object", "newName" },
            ["add_team"] = new[] { "name", "members", "travel", "kind", "x", "y", "z", "parent", "set" },
            ["invoke"] = new[] { "object", "action" },
            ["place_model"] = new[] { "asset", "name", "x", "y", "z", "rotY", "scale", "parent", "near", "side", "gap", "align", "count", "step", "along", "box", "colour", "hiddenParts" },
            ["load_table"] = new[] { "object", "file", "sheet", "readAtRun" },
            ["repeat"] = new[] { "group", "count", "offset", "names", "connectFrom", "connectTo" },
        };

        // a key the operation does not have is refused, never ignored (a mistyped one left the default without a word)
        private static void RefuseUnknownKeys(string kind, JObject op, int i)
        {
            if (!OperationKeys.TryGetValue(kind, out var keys)) return;
            var unknown = op.Properties().Where(p => p.Name != "op" && p.Value.Type != JTokenType.Null && !keys.Contains(p.Name)).Select(p => p.Name).ToList();
            if (unknown.Count > 0)
                throw new ArgumentException($"operation {i + 1}: {kind} takes {string.Join(", ", keys)} — not {string.Join(", ", unknown)}." + SimuLean.Serialization.NameSuggestions.DidYouMean(unknown[0], keys));
        }

        private static readonly string[] MoveKeys = { "op", "object", "x", "y", "z", "near", "side", "gap", "align", "rotY" };

        // a move as simulean_move does it (x / z or near side gap align, and rotY): an unknown key is refused, never ignored
        private static object MoveOperation(JObject op, int i)
        {
            var unknown = op.Properties().Select(pr => pr.Name).Where(k => !MoveKeys.Contains(k)).ToList();
            if (unknown.Count > 0)
                throw new ArgumentException($"operation {i + 1}: move takes {string.Join(", ", MoveKeys.Skip(1))} — not {string.Join(", ", unknown)}.");
            string name = Text(op, "object", i);
            if (op["near"] == null || op["near"].Type == JTokenType.Null)
            {
                var beside = new[] { "side", "gap", "align" }.Where(k => op[k] != null).ToList();
                if (beside.Count > 0)
                    throw new ArgumentException($"operation {i + 1}: {string.Join(" / ", beside)} place it beside another object: give \"near\" too (or x and z).");
                if (op["rotY"] == null && op["y"] == null) { Coordinate(op, "x", i); Coordinate(op, "z", i); }   // the coordinates' own errors
            }
            else if (op["x"] != null || op["z"] != null)
                throw new ArgumentException($"operation {i + 1}: x / z or \"near\", not both: near places it beside another object.");
            return SimuLeanEditCommands.MoveCommand(name, Opt(op, "x"), Opt(op, "z"), Opt(op, "near"), Opt(op, "side"), Opt(op, "gap"), Opt(op, "align"),
                                                    "", "", "", "", "", "", false, false, "", Opt(op, "rotY"), Opt(op, "y"));
        }

        // "No object 'T'" for a name the list creates further on: the operations run in list order
        private static string LaterCreation(string message, int at, Dictionary<string, int> createdAt, List<EditTemplates.Edit> edits)
        {
            var m = System.Text.RegularExpressions.Regex.Match(message ?? "", @"No object '([^']+)'");
            return m.Success && createdAt.TryGetValue(m.Groups[1].Value, out int k) && k > at
                ? $" — '{m.Groups[1].Value}' is created later in this list ({edits[k].Label}): the operations run in order, put it before."
                : "";
        }

        // a short result per operation (the full answers would fill the agent's context)
        private static JObject Brief(string kind, JObject o)
        {
            var b = new JObject { ["op"] = kind };
            // a team's speed and where it came from (its kind): the brief asked speed is easy to override silently
            foreach (string k in new[] { "name", "team", "speed", "speedFrom", "object", "moved", "from", "to", "removed", "copies" })
                if (o[k] != null) b[k] = o[k];
            if (kind == "move" && o["at"] != null) b["at"] = o["at"];
            if (kind == "move" && o["near"] != null) b["near"] = o["near"];
            // the members' names: a team's metric or downtime target names a member (Operators_1), which was guessed
            if (kind == "add_team" && o["members"] is JArray members) b["members"] = members;
            // a set that took list items out: which ones
            if (kind == "set" && o["removed"] != null && o["items"] is JArray items) b["items"] = items;
            // what a table's reading and a model's place say is told as a warning: the summary shows no result of its own
            var told = new JArray((o["warnings"] as JArray ?? new JArray()).Select(x => x.DeepClone()));
            if (kind == "load_table" && o["notes"] is JArray notes) foreach (var x in notes) told.Add($"{(string)o["source"]}: {x}");
            // what the copies lack or share with the original
            if (kind == "repeat" && o["notes"] is JArray lacks) foreach (var x in lacks) told.Add(x.DeepClone());
            if (kind == "place_model" && o["problems"] is JArray problems) foreach (var x in problems) told.Add(x.ToString(Newtonsoft.Json.Formatting.None).Trim('"'));
            if (told.Count > 0) b["warnings"] = told;
            if (o["renamedInTexts"] is JArray texts && texts.Count > 0) b["renamedInTexts"] = texts;
            // a tool placed beside the model: where, [x, z]
            if (o["placedAt"] != null && o["placedAt"].Type == JTokenType.String && o["position"] is JArray pos && pos.Count == 3)
                b["placedAt"] = new JArray(Math.Round((double)pos[0], 1), Math.Round((double)pos[2], 1));
            if (kind == "add" && o["runs"] != null) b["runs"] = o["runs"];   // a wall: from its place, which is its start, to where
            return b;
        }

        private static string Describe(JObject op)
        {
            foreach (string k in new[] { "name", "object", "from", "group" })
                if (op[k] != null) return " " + (string)op[k] + (k == "from" && op["to"] != null ? " → " + (string)op["to"] : "");
            return "";
        }

        private static string Text(JObject op, string key, int i)
        {
            var v = op[key];
            if (v == null || v.Type == JTokenType.Null) throw new ArgumentException($"operation {i + 1}: no \"{key}\".");
            return Value(v);
        }

        private static string Opt(JObject op, string key) => op[key] == null || op[key].Type == JTokenType.Null ? "" : Value(op[key]);

        private static bool Flag(JObject op, string key, int i)
        {
            string v = Opt(op, key);
            if (v == "" || v == "false") return false;
            return v == "true" ? true : throw new ArgumentException($"operation {i + 1}: \"{key}\" = '{v}' is not true or false.");
        }

        private static float Num(JObject op, string key) => op[key] == null ? 0f : (float)op[key];

        // the operation says where: an x or a z of 0 is then a place like any other
        private static bool PlaceGiven(JObject op) => Opt(op, "x") != "" || Opt(op, "y") != "" || Opt(op, "z") != "";

        // a coordinate an operation must give (a move without x or z would put the object at 0)
        private static float Coordinate(JObject op, string key, int i)
        {
            var v = op[key];
            if (v == null || v.Type == JTokenType.Null) throw new ArgumentException($"operation {i + 1}: no \"{key}\".");
            if (v.Type == JTokenType.Integer || v.Type == JTokenType.Float) return (float)v;
            if (float.TryParse((string)v, NumberStyles.Float, CultureInfo.InvariantCulture, out float f)) return f;
            throw new ArgumentException($"operation {i + 1}: \"{key}\" = '{v}' is not a number.");
        }

        private static string Value(JToken v)
        {
            switch (v.Type)
            {
                case JTokenType.Integer:
                case JTokenType.Float: return ((double)v).ToString("R", CultureInfo.InvariantCulture);
                case JTokenType.Boolean: return (bool)v ? "true" : "false";
                case JTokenType.String: return (string)v;
                case JTokenType.Array: return string.Join(",", v.Select(Value));
                default: return v.ToString(Newtonsoft.Json.Formatting.None);
            }
        }

        // ── repeat ───────────────────────────────────────────────────────────

        [CliCommand("simulean_repeat", "Copy a group of objects (elements, with their children) N times, each copy moved by the " +
                                       "offset and renamed by the pattern (a group placed by a preset gives its copy's name to the parts that carry its own: 'L9' → 'L9_1', 'L9 Machine' → 'L9_1 Machine'; with a pattern without {name} the others get it before theirs); connections inside the group point to the copy's own " +
                                       "members, connections to objects outside it are kept. A member that a function of a copy's expressions reads " +
                                       "(get('Queue', 'x')) becomes the copy's own member (renamedInTexts lists them); other texts that still name " +
                                       "the original are warned, not changed. connectFrom 'Outside>Member;…' connects " +
                                       "an outside element to each copy's member; connectTo 'Member>Outside;…' each copy's member to " +
                                       "an outside element. The copies join the downtimes that stop their original, and the notes say which and how to take one out. One undo step.", Tags = new[] { Tag })]
        public static object Repeat(
            [CliArg("group", "The objects to copy, 'A;B;C' (names or paths).", Required = true)] string group,
            [CliArg("count", "Number of copies.")] int count = 1,
            [CliArg("offset", "Move of each copy from the previous one, 'x,y,z' (e.g. '0,0,6').")] string offset = "",
            [CliArg("names", "Name pattern of the copies: {name} = the original's, {i} = the copy's number 1…N, which the pattern must hold, for one copy too (default '{name}_{i}').")] string names = "",
            [CliArg("connectFrom", "Outside elements feeding each copy: 'Router>Queue;…' (Queue = the member of the group).")] string connectFrom = "",
            [CliArg("connectTo", "Each copy feeding outside elements: 'Station>Exit;…'.")] string connectTo = "")
            => AgentReply.Of(() => RepeatOf(group, count, offset, names, connectFrom, connectTo));

        private static object RepeatOf(string group, int count, string offset, string names, string connectFrom, string connectTo, EditSession session = null)
        {
            if (count < 1 || count > 500) throw new ArgumentException($"count: {count} is not between 1 and 500.");
            var originals = (group ?? "").Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(n => FindWhole(n.Trim())).Distinct().ToList();
            if (originals.Count == 0) throw new ArgumentException("group: name the objects to copy, 'A;B;C'.");
            if (originals.Any(a => originals.Any(b => a != b && a.transform.IsChildOf(b.transform))))
                throw new ArgumentException("group: an object is inside another of the group (its parent copies it).");
            Vector3 step = string.IsNullOrWhiteSpace(offset) ? Vector3.zero : ParseVector(offset);
            string pattern = string.IsNullOrWhiteSpace(names) ? "{name}_{i}" : names;
            if (!pattern.Contains("{i}")) throw new ArgumentException($"names: the pattern needs {{i}}, the copy's number, and '{names.Trim()}' has none: write '{names.Trim()} {{i}}', or leave it " +
                                            "empty for '{name}_{i}'" + (count == 1 ? "; then simulean_rename gives the one copy any name." : "."));
            var from = Links(connectFrom, "connectFrom");
            var to = Links(connectTo, "connectTo");
            var memberNames = new HashSet<string>(originals.SelectMany(o => o.GetComponentsInChildren<Transform>(true)).Select(t => t.name));
            foreach (var (outside, member) in from) { if (!memberNames.Contains(member)) throw new ArgumentException($"connectFrom: '{member}' is not in the group."); FindObject(outside); }
            foreach (var (member, outside) in to) { if (!memberNames.Contains(member)) throw new ArgumentException($"connectTo: '{member}' is not in the group."); FindObject(outside); }

            Undo.IncrementCurrentGroup();
            int undo = Undo.GetCurrentGroup();
            var sceneNames = originals.Any(o => o.GetComponentInChildren<PresetGroup>(true) != null) ? NamesTaken(new HashSet<GameObject>()).Keys.ToList() : null;
            var copies = new List<List<string>>();
            var copiesOf = new List<(SElement original, SElement copy)>();
            List<Func<string>> joined;
            var renamedInTexts = new List<string>();
            var warnings = new List<string>();
            try
            {
                for (int i = 1; i <= count; i++)
                {
                    var map = new Dictionary<Object, Object>();
                    var made = new List<GameObject>();
                    foreach (var original in originals)
                    {
                        var copy = Object.Instantiate(original, original.transform.parent);
                        copy.transform.SetPositionAndRotation(original.transform.position + step * i, original.transform.rotation);
                        copy.transform.SetSiblingIndex(original.transform.GetSiblingIndex() + 1 + (i - 1) * originals.Count);
                        Undo.RegisterCreatedObjectUndo(copy, "Repeat");
                        Pair(original.transform, copy.transform, map);
                        made.Add(copy);
                    }
                    // names first (unique), then the references inside the group remapped to this copy: the objects of the
                    // group itself always (decoration too: its copies kept Unity's "(Clone)" and were not listed),
                    // the model objects inside them (the decoration's parts keep their names)
                    var renamed = new Dictionary<string, string>();
                    string Copied(string original) => pattern.Replace("{name}", original).Replace("{i}", i.ToString(CultureInfo.InvariantCulture));
                    // a preset's group, itself copied or in what is: its parts carry the copy's name, as they do its own
                    var groups = new Dictionary<GameObject, NamePlan>();
                    GameObject GroupOf(Transform t)
                    {
                        for (; t != null; t = t.parent) if (groups.ContainsKey(t.gameObject)) return t.gameObject;
                        return null;
                    }
                    foreach (var copy in made.SelectMany(c => c.GetComponentsInChildren<PresetGroup>(true)).Select(g => g.gameObject).ToList())
                    {
                        if (GroupOf(copy.transform) != null) continue;   // a group in a group goes with it
                        var original = (GameObject)map.First(kv => kv.Value == copy).Key;
                        copy.name = original.name;
                        // a pattern without the original's name gives every part the same: those that do not carry the group's get it before their own
                        string named = Copied(original.name);
                        var plan = groups[copy] = NamePlan.WithParts(copy, new[] { original.name, copy.GetComponent<PresetGroup>().partsName }, named,
                                                                     pattern.Contains("{name}") ? Copied : (Func<string, string>)(n => $"{named} {n}"));
                        plan.EnsureFree();
                        plan.Apply(null);
                        foreach (var (_, was, now) in plan.Objects) renamed[was] = now;
                    }
                    foreach (var copy in made)
                        foreach (var t in copy.GetComponentsInChildren<Transform>(true))
                        {
                            if (GroupOf(t) != null) continue;
                            if (t != copy.transform && !IsModelObject(t.gameObject)) continue;
                            string original = ((GameObject)map.First(kv => kv.Value == t.gameObject).Key).name;
                            string n = Copied(original);
                            EnsureFreeName(n, t.gameObject);
                            t.gameObject.name = n;
                            renamed[original] = n;
                        }
                    // with the names the copies keep in their fields and those a sorter's parts derive from its own
                    var every = new Dictionary<string, string>(renamed);
                    foreach (var plan in groups.Values) foreach (var kv in plan.Names) every[kv.Key] = kv.Value;
                    foreach (var kv in map)
                        if (kv.Key is ICompositeElement original && kv.Value is ICompositeElement copied)
                            foreach (var (was, now) in original.PartNames().Zip(copied.PartNames(), (a, b) => (a, b))) if (was != now) every[was] = now;
                    var plain = new Renames(every);
                    var inside = groups.ToDictionary(g => g.Key, g => g.Value.Inside(sceneNames, every));
                    foreach (var copy in made)
                        foreach (var c in copy.GetComponentsInChildren<Component>(true))
                        {
                            Remap(c, map);
                            RenameInTexts(c, c != null && GroupOf(c.transform) is GameObject its ? inside[its] : plain, renamedInTexts, warnings);
                        }
                    foreach (var (outside, member) in from) Connect(outside, renamed.TryGetValue(member, out var m1) ? m1 : member);
                    foreach (var (member, outside) in to) Connect(renamed.TryGetValue(member, out var m2) ? m2 : member, outside);
                    copies.Add(renamed.Values.ToList());
                    copiesOf.AddRange(map.Where(kv => kv.Key is SElement).Select(kv => ((SElement)kv.Key, (SElement)kv.Value)));
                }
                joined = JoinDowntimes(originals, copiesOf);
            }
            catch
            {
                TeamMemberPreviews.Revert(undo);
                throw;
            }
            var notes = RepeatNotes(originals, from, to);
            if (session != null) session.Joined.AddRange(joined);
            else notes.AddRange(Told(joined));
            Undo.CollapseUndoOperations(undo);
            Undo.SetCurrentGroupName($"SimuLean: repeat {count}");
            EditorSceneManager.MarkSceneDirty(originals[0].scene);
            return new { copies, renamedInTexts, warnings, notes };
        }

        // The copies stop as their original does: each joins the downtimes outside the group that stop it (one inside the group was
        // copied with it, for the copy). A sentence for each downtime, with the names that things have when it is asked (a later edit of
        // the same list may rename them); null once none of the copies is among its targets.
        private static List<Func<string>> JoinDowntimes(List<GameObject> originals, List<(SElement original, SElement copy)> copies)
        {
            var told = new List<Func<string>>();
            foreach (var d in UnityCompat.FindAll<UnityDowntime>(true).Where(d => d.gameObject.scene == originals[0].scene && !originals.Any(o => d.transform.IsChildOf(o.transform)))
                                         .OrderBy(d => d.name, StringComparer.Ordinal))
            {
                var stops = copies.Where(c => d.targets.Contains(c.original) && !d.targets.Contains(c.copy) && !copies.Any(x => x.copy.gameObject == d.gameObject || d.transform.IsChildOf(x.copy.transform))).ToList();
                if (stops.Count == 0) continue;
                Undo.RecordObject(d, "Repeat");
                foreach (var (original, copy) in stops)
                {
                    int at = d.targets.IndexOf(original);
                    string key = at < d.targetKeys.Count ? d.targetKeys[at] : "";
                    // the rows of a timetable name the original: written for both, so that they stay together when it is renamed
                    if (d.kind == UnityDowntime.DowntimeKind.Timetable && string.IsNullOrEmpty(key)) key = original.name;
                    if (d.targetKeys.Count > 0 || !string.IsNullOrEmpty(key))
                    {
                        while (d.targetKeys.Count < d.targets.Count) d.targetKeys.Add("");
                        d.targetKeys[at] = key;
                        d.targetKeys.Add(key);
                    }
                    d.targets.Add(copy);
                }
                PrefabUtility.RecordPrefabInstancePropertyModifications(d);
                EditorUtility.SetDirty(d);
                told.Add(() => Joined(d, stops));
            }
            return told;
        }

        private static string Joined(UnityDowntime d, List<(SElement original, SElement copy)> stops)
        {
            var still = d == null ? null : stops.Where(s => s.copy != null && d.targets.Contains(s.copy)).ToList();
            if (still == null || still.Count == 0) return null;
            var of = still.Where(s => s.original != null).Select(s => s.original.name).Distinct().ToList();
            return $"The copies {TravelEffects.Names(still.Select(s => s.copy.name))} joined the downtime '{d.name}', which stops the {(of.Count == 0 ? "original, removed since" : $"original{(of.Count == 1 ? "" : "s")} {TravelEffects.Names(of)}")}: " +
                   "a copy stops as its original does (repeat did not do this before). Where one should not stop, take it out: " +
                   $"simulean_set object='{d.name}' key='targets[{still[0].copy.name}]' remove=true" +
                   // its key stands at the same place of the list beside
                   (d.targetKeys.Count > 0 ? $", and its key: key='targetKeys[{d.targets.IndexOf(still[0].copy)}]' remove=true." : ".");
        }

        internal static IEnumerable<string> Told(IEnumerable<Func<string>> joined) => joined.Select(j => j()).Where(t => t != null);

        // What the copies share with the original, and what each lacks that the original has: right in some models, so it is told,
        // not refused.
        private static List<string> RepeatNotes(List<GameObject> originals, List<(string, string)> from, List<(string, string)> to)
        {
            var notes = new List<string>();
            var group = originals.SelectMany(o => o.GetComponentsInChildren<SElement>(true)).ToList();
            var inside = new HashSet<Transform>(originals.SelectMany(o => o.GetComponentsInChildren<Transform>(true)));
            var outside = UnityCompat.FindAll<SElement>(true).Where(e => e != null && !inside.Contains(e.transform) && e.gameObject.scene == originals[0].scene).ToList();
            foreach (var e in group)
            {
                foreach (var node in new[] { e.location, e.pickupLocation }.Where(n => n != null && !inside.Contains(n.transform)).Distinct())
                    notes.Add($"The copies of '{e.name}' stand at its own location node '{node.name}', which is not in the group: give each its node (location) if they are elsewhere.");
                // the copies were made after `outside` was fed: only what feeds the original itself counts
                var feeders = outside.Where(o => o.SendsTo(e)).Select(o => o.name).ToList();
                bool linked = from.Any(l => l.Item2 == e.name);
                if (feeders.Count > 0 && !linked)
                    notes.Add($"'{e.name}' is fed by {string.Join(", ", feeders.Select(f => $"'{f}'"))}, its copies are not: connectFrom='{feeders[0]}>{e.name}' feeds them.");
                if (feeders.Count == 0 && linked && !group.Any(o => o.SendsTo(e)))
                    notes.Add($"connectFrom feeds the copies only: nothing feeds the original '{e.name}'.");
                if (to.Any(l => l.Item1 == e.name) && !group.Concat(outside).Any(o => e.SendsTo(o)))
                    notes.Add($"connectTo connects the copies only: the original '{e.name}' leads nowhere.");
            }
            return notes;
        }

        private static List<(string, string)> Links(string text, string what)
        {
            var list = new List<(string, string)>();
            foreach (string part in (text ?? "").Split(';'))
            {
                if (string.IsNullOrWhiteSpace(part)) continue;
                int gt = part.IndexOf('>');
                if (gt <= 0 || gt == part.Length - 1) throw new ArgumentException($"{what}: '{part}' is not 'A>B'.");
                list.Add((part.Substring(0, gt).Trim(), part.Substring(gt + 1).Trim()));
            }
            return list;
        }

        // the original's objects → the copy's (the same hierarchy): GameObjects and their components by position
        private static void Pair(Transform original, Transform copy, Dictionary<Object, Object> map)
        {
            map[original.gameObject] = copy.gameObject;
            var a = original.GetComponents<Component>();
            var b = copy.GetComponents<Component>();
            for (int k = 0; k < Math.Min(a.Length, b.Length); k++) if (a[k] != null) map[a[k]] = b[k];
            for (int k = 0; k < Math.Min(original.childCount, copy.childCount); k++) Pair(original.GetChild(k), copy.GetChild(k), map);
        }

        private static bool IsModelObject(GameObject go)
            => go.GetComponent<SElement>() != null || go.GetComponent<UnityResourceTeam>() != null
               || go.GetComponent<UnitySimList>() != null || go.GetComponent<UnityDataTable>() != null;

        private static void Remap(Component c, Dictionary<Object, Object> map)
        {
            if (c == null) return;
            var so = new SerializedObject(c);
            var p = so.GetIterator();
            bool changed = false;
            while (p.Next(true))
                if (p.propertyType == SerializedPropertyType.ObjectReference && p.objectReferenceValue != null
                    && map.TryGetValue(p.objectReferenceValue, out var copy))
                {
                    p.objectReferenceValue = copy;
                    changed = true;
                }
            if (changed) so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static readonly string[] OwnNameFields = { "teamName", "listName", "tableName" };

        private static bool IsExpressionText(Component c, SerializedProperty p) => Editor.ExpressionField.AttributeOf(c.GetType(), p.propertyPath) != null;

        // the functions whose first argument names an element, team, list or table
        private static readonly System.Text.RegularExpressions.Regex NamesAnObject =
            new System.Text.RegularExpressions.Regex(@"\b(content|free|get|stat|param|count|eye|team|list|table|cell|rows|sum)\s*\(\s*$");

        // A copy's texts name the members by name, which no reference follows: in an expression the name a function reads
        // becomes the copy's; anywhere else — a type or label compared, a message — it may be just a word, so it is only told.
        // In a group that carries its name, the names of its parts follow wherever its own texts say them (Renames).
        internal static void RenameInTexts(Component c, Renames renamed, List<string> changes, List<string> warnings, string undo = null)
        {
            if (!(c is MonoBehaviour) || !IsSimuLean((MonoBehaviour)c)) return;
            var so = new SerializedObject(c);
            var p = so.GetIterator();
            bool changed = false;
            while (p.Next(true))
            {
                if (p.propertyType != SerializedPropertyType.String || string.IsNullOrEmpty(p.stringValue) || p.propertyPath == "m_Name") continue;
                // the team's, list's or table's own name, kept in a field beside the object's
                if (OwnNameFields.Contains(p.propertyPath) && renamed.TryGet(p.stringValue, out string own) && own == c.gameObject.name)
                {
                    p.stringValue = own;
                    changed = true;
                    continue;
                }
                if (renamed.Fields && PartNameField.IsMatch(p.propertyPath) && (c is UnityResourceTeam || c is UnitySimList || c is UnityDataTable || c is UnityTransportNode))
                {
                    if (!renamed.TryGet(p.stringValue, out string its)) continue;
                    p.stringValue = its;
                    changed = true;
                    continue;
                }
                string text = p.stringValue, place = $"{c.gameObject.name}.{Friendly(p.propertyPath)}";
                if (IsExpressionText(c, p))
                {
                    var names = new List<string>();
                    var words = new List<string>();
                    string now = System.Text.RegularExpressions.Regex.Replace(text, @"'(?:[^']|'')*'|""(?:[^""]|"""")*""", m =>
                    {
                        string quote = m.Value.Substring(0, 1), named = m.Value.Substring(1, m.Length - 2).Replace(quote + quote, quote);
                        if (!renamed.TryGet(named, out string to))
                        {
                            // a value made with a name ('L9 Machine cleared')
                            to = renamed.Rewrite(named, names);
                            if (renamed.Fields && to == named) words.AddRange(renamed.In(named));
                            return to == named ? m.Value : quote + to.Replace(quote, quote + quote) + quote;
                        }
                        var reads = NamesAnObject.Match(text.Substring(0, m.Index));
                        if (!renamed.Follows(reads.Success ? reads.Groups[1].Value : null, named))
                        {
                            if (!reads.Success) words.Add(named);
                            return m.Value;
                        }
                        names.Add(to);
                        return quote + to.Replace(quote, quote + quote) + quote;
                    });
                    if (words.Count > 0)
                        warnings.Add($"{place} still has {string.Join(", ", words.Distinct().Select(n => $"'{n}'"))}, a group member's name, as a value ('{text}'): change it if the copy should name its own.");
                    if (names.Count == 0) continue;
                    p.stringValue = now;
                    changed = true;
                    changes.Add($"{place}: {Listed(names)}");
                    continue;
                }
                var followed = new List<string>();
                string written = renamed.Rewrite(text, followed);
                if (followed.Count > 0)
                {
                    p.stringValue = written;
                    changed = true;
                    changes.Add($"{place}: {Listed(followed)}");
                }
                var still = renamed.In(text).Where(n => followed.Count == 0 || !renamed.Follows(null, n)).ToList();
                if (still.Count > 0) warnings.Add($"{place} still names {string.Join(", ", still.Select(n => $"'{n}'"))} in a text ('{text}'): change it if the copy should name its own.");
            }
            if (!changed) return;
            if (undo != null) Undo.RegisterCompleteObjectUndo(c, undo);
            so.ApplyModifiedPropertiesWithoutUndo();
            if (undo != null) EditorUtility.SetDirty(c);
        }

        // the fields that hold the name of a part: a team's and its members', a list's, a table's, a node's
        private static readonly System.Text.RegularExpressions.Regex PartNameField =
            new System.Text.RegularExpressions.Regex(@"^(teamName|listName|tableName|nodeId|members\.Array\.data\[\d+\]\.name)$");

        // a sorter's condition may read forty parts
        private static string Listed(List<string> names)
        {
            var all = names.Distinct().ToList();
            return string.Join(", ", all.Take(6)) + (all.Count > 6 ? $" and {all.Count - 6} more" : "");
        }

        private static Vector3 ParseVector(string text)
        {
            var parts = text.Split(',').Select(x => x.Trim()).ToArray();
            if (parts.Length != 3 || !parts.All(x => float.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
                throw new ArgumentException($"offset: '{text}' is not 'x,y,z' (e.g. '0,0,6').");
            return new Vector3(float.Parse(parts[0], CultureInfo.InvariantCulture), float.Parse(parts[1], CultureInfo.InvariantCulture),
                               float.Parse(parts[2], CultureInfo.InvariantCulture));
        }

        // ── invoke ───────────────────────────────────────────────────────────

        [CliCommand("simulean_invoke", "Run an action of an object's components: one marked for agents ([SimuLeanAction]: fill a " +
                                       "travel matrix, rebuild a floor zone, bake a walk grid…) or a context-menu action. Without " +
                                       "action, lists them. Undoable.", Tags = new[] { Tag })]
        public static object Invoke(
            [CliArg("object", "The object (name or path).", Required = true)] string @object,
            [CliArg("action", "The action's method name or menu label (empty = list them).")] string action = "")
            => AgentReply.Of(() => InvokeOf(@object, action));

        private static object InvokeOf(string objectName, string action)
        {
            var go = FindObject(objectName);
            var actions = Actions(go);
            if (string.IsNullOrWhiteSpace(action))
                return new { @object = go.name, actions = actions.Select(a => new { component = a.component.GetType().Name, action = a.name, a.description }).ToList() };
            var match = actions.Where(a => string.Equals(a.name, action.Trim(), StringComparison.OrdinalIgnoreCase)
                                           || string.Equals(a.label, action.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (match.Count == 0)
                throw new ArgumentException($"'{go.name}' has no action '{action}'" + (actions.Count == 0 ? "." : $" (it has {string.Join(", ", actions.Select(a => a.name))})."));
            if (match.Count > 1) throw new ArgumentException($"'{action}' is an action of several components of '{go.name}'.");
            var (component, method, name, _, _) = match[0];
            Undo.RegisterFullObjectHierarchyUndo(go, "Invoke " + name);
            method.Invoke(component, null);
            EditorUtility.SetDirty(component);
            if (go.scene.IsValid()) EditorSceneManager.MarkSceneDirty(go.scene);
            return new { @object = go.name, component = component.GetType().Name, action = name, ran = true };
        }

        private static List<(Component component, MethodInfo method, string name, string label, string description)> Actions(GameObject go)
        {
            var list = new List<(Component, MethodInfo, string, string, string)>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var c in go.GetComponents<Component>())
            {
                if (c == null) continue;
                foreach (var m in c.GetType().GetMethods(flags))
                {
                    if (m.GetParameters().Length != 0 || m.ContainsGenericParameters) continue;
                    var mark = m.GetCustomAttribute<SimuLeanActionAttribute>();
                    var menu = m.GetCustomAttribute<ContextMenu>();
                    if (mark == null && menu == null) continue;
                    list.Add((c, m, m.Name, menu?.menuItem ?? m.Name, mark?.Description ?? menu?.menuItem ?? ""));
                }
            }
            return list;
        }
    }
}
