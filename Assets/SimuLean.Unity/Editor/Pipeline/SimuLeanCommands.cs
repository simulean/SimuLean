using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using SimuLean.Optimization;
using SimuLean.Results;
using SimuLean.Serialization;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// SimuLean commands of the Unity pipeline / MCP: build a model in the open scene and study
    /// it headless without <c>eval</c> C#. Self-describing: <c>simulean_types</c> lists what can be placed (the Library's
    /// entries), <c>simulean_params</c> an element's fields (what <c>simulean_set</c> writes) and its catalog keys (what
    /// <c>simulean_run_headless --set</c> varies). Elements are named by their GameObject name or hierarchy path.
    /// Scene changes are undoable; runs never change the scene. Every answer carries <c>errors</c> and <c>warnings</c>:
    /// what was logged while the command ran (<see cref="AgentReply"/>).
    /// </summary>
    public static partial class SimuLeanCommands
    {
        private const string Tag = "simulean";

        // ── describing ───────────────────────────────────────────────────────

        [CliCommand("simulean_types", "List the SimuLean element types and tools that can be placed (the Library's entries: by " +
                                      "default the Core pack's, each other pack as one line; pack=<name> or pack=all lists them); with " +
                                      "'type', that type's fields (simulean_set), the keys of every distribution, the fields of its " +
                                      "lists' items and its catalog keys (simulean_run_headless factors; textFactors: the text settings, varied by texts). Compact by default: the groups " +
                                      "every element shares are counted, not listed (detail=full or fields=<group> lists them). One type " +
                                      "answers that type's object — over ~40 KB a page at a time (page.next gives the next page's arguments); " +
                                      "several (type=A,B) answer {types: [one object per type]}.", Tags = new[] { Tag })]
        public static object Types([CliArg("type", "A Library name, component type or engine type, in any case, with or without spaces / hyphens " +
                                               "(e.g. 'Multi-Server', 'MultiServer', 'UnityMultiServer'); several comma-separated ('Queue,Sink'); empty = all.")] string type = "",
                                   [CliArg("detail", "Fields shown: " + DetailHelp + ".")] string detail = "compact",
                                   [CliArg("fields", "Only the fields and catalog keys under these paths, comma-separated (e.g. 'processBy,outputStrategy').")] string fields = "",
                                   [CliArg("pack", "Without 'type': the entries listed — empty = the Core pack's (decoration left out) plus one line per other " +
                                                   "pack; a pack (Core, Continuous, Manufacturing, Intralogistics, Automotive, Healthcare, Shipbuilding, Ports, Roads, Airport), a group (Flow, Presets, Resources, " +
                                                   "Transport…), a module (Storage, Processors…) or a role (Stations, Templates, Visuals…); all = every entry.")] string pack = "",
                                   [CliArg("offset", "One type's answer over ~40 KB comes in pages (each field, tip, catalog key… is one part): the " +
                                                     "first part of a page, from 0; the page's next gives it. A pack listing over the limit too: the " +
                                                     "first entry listed whole, its next gives it.")] int offset = 0)
            => AgentReply.Of(() =>
            {
                // several types in one call
                var names = (type ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().ToList();
                if (offset < 0) throw new ArgumentException($"offset: {offset} — the first part of a page, from 0.");
                if (offset > 0 && names.Count > 1) throw new ArgumentException("offset pages one type's answer: give one type.");
                if (offset > 0 && names.Count == 0 && string.IsNullOrWhiteSpace(pack))
                    throw new ArgumentException("offset pages one type's answer or a pack listing: give type or pack.");
                if (names.Count == 0) return TypeList(pack, offset);
                if (!string.IsNullOrWhiteSpace(pack)) throw new ArgumentException("pack filters the list (no type): give type or pack, not both.");
                if (names.Count <= 1) return TypePages(TypesOf(names[0], detail, fields), names[0], detail, fields, offset);
                // each type on its own: one unknown name does not lose the others; a type without a field under the
                // filter answers an empty list (the filter is the caller's question to every type, not an error)
                var types = new List<object>();
                int size = 0;
                var briefed = new List<string>();
                foreach (string n in names)
                {
                    object one;
                    try { one = TypesOf(n, detail, fields); }
                    catch (ArgumentException e) when (!string.IsNullOrWhiteSpace(fields) && e.Message.StartsWith("fields: no field under", StringComparison.Ordinal))
                    { one = new Dictionary<string, object> { ["name"] = n, ["fields"] = new object[0], ["note"] = e.Message.Substring("fields: ".Length) }; }
                    catch (ArgumentException e) { one = new { type = n, error = e.Message }; }
                    int length = AnswerSize(one);
                    // past the size an agent's tool takes, the rest by name and description only (a spilled answer is unread)
                    if (types.Count > 0 && size + length > MaxAnswer && one is Dictionary<string, object> d)
                    {
                        types.Add(new Dictionary<string, object> { ["name"] = d["name"], ["description"] = d.TryGetValue("description", out var x) ? x : null });
                        briefed.Add((string)d["name"]);
                        continue;
                    }
                    size += length;
                    types.Add(one);
                }
                if (briefed.Count == 0) return (object)new { types };
                return new { types, note = $"{string.Join(", ", briefed)}: name and description only (the answer would pass ~{MaxAnswer / 1000} KB) — " +
                                           "ask them one at a time or with fields=." };
            });

        /// <summary>One type's answer as an agent's tool reads it: within <see cref="MaxAnswer"/> as it is; larger, a page at a
        /// time (<see cref="AnswerPages.Parts"/>: each field, list-item syntax, tip, catalog key… one part), the page's
        /// <c>next</c> giving the same arguments and the next offset — walked to the end, the pages joined are the answer.</summary>
        private static object TypePages(object answer, string type, string detail, string fields, int offset)
        {
            int room = MaxAnswer - 200;   // the reply adds its errors and warnings
            if (offset == 0 && AnswerSize(answer) <= room) return answer;
            var plain = (Dictionary<string, object>)SimuLean.Data.MiniJson.Parse(Newtonsoft.Json.Linq.JObject.FromObject(answer).ToString());
            string Quoted(string v) => v.Any(char.IsWhiteSpace) || v.Contains(',') ? $"'{v}'" : v;
            string more = "simulean_types type=" + Quoted(type.Trim())
                          + (string.IsNullOrWhiteSpace(detail) || detail.Trim().Equals("compact", StringComparison.OrdinalIgnoreCase) ? "" : " detail=" + detail.Trim())
                          + (string.IsNullOrWhiteSpace(fields) ? "" : " fields=" + Quoted(fields.Trim()));
            return AnswerPages.Parts(plain, offset, more, room, "Fewer fields: fields=<group>,… (the fields under those paths).", AnswerSize);
        }

        /// <summary>The characters (indented, as an MCP client shows an answer) above which an answer is cut or paged, saying
        /// how to read the rest: a study's (<see cref="AnswerPages.Study"/>), a multi-type or long <c>simulean_types</c> list,
        /// <c>simulean_vocabulary</c> (an index of its sections). Above ~50 KB an agent's tool spills the answer to a file it
        /// may not read. A test lowers it.</summary>
        internal static int MaxAnswer = AnswerPages.MaxChars;

        /// <summary>The length of an answer as an MCP client shows it (indented JSON), the same on every system: a line break is one character, as in
        /// <see cref="AnswerPages.SizeOf"/>, which decides what is answered in parts.</summary>
        internal static int AnswerSize(object answer) => Newtonsoft.Json.JsonConvert.SerializeObject(answer, Newtonsoft.Json.Formatting.Indented).Replace("\r\n", "\n").Length;

        [Newtonsoft.Json.JsonObject(ItemNullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        private sealed class TypeRow
        {
            [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)] public string name, group, module, role, pack, component, variantOf, description, places;
            /// <summary>A preset of a pack that is not installed: <c>false</c> (left out when it can be placed).</summary>
            [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)] public bool? installed;
            /// <summary>The packs a preset needs besides its own.</summary>
            [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)] public string[] requires;
            [Newtonsoft.Json.JsonIgnore] public bool decor;
            [Newtonsoft.Json.JsonIgnore] public SimuLeanWindow.Entry entry;
        }

        /// <summary>
        /// The list of <c>simulean_types</c> without a type (~130 entries, mostly sector and
        /// decoration presets, in every first call). Default: the Core pack's entries without decoration, each other pack and the
        /// decoration as one line (count and names); <paramref name="pack"/> = a pack, a group, a module or a role lists those (with
        /// decoration), <c>all</c> every entry. A preset names the type it places (<c>variantOf</c>: Pallet Rack → Storage Rack).
        /// </summary>
        private static object TypeList(string pack, int offset = 0)
        {
            var entries = SimuLeanWindow.CollectEntries();
            // a preset that needs a pack which is not installed is not listed (simulean_add_element says why it is refused)
            var rows = entries.Where(e => !e.Hidden && e.Available).Select(e => new TypeRow
            {
                name = e.Name, group = e.Group, module = e.MenuPath == null ? e.Subgroup : null, role = e.Role, pack = e.Pack, component = e.Type?.Name, description = e.Description,
                installed = e.NotInstalled ? false : (bool?)null, requires = e.Requires.Length > 0 ? e.Requires : null,
                variantOf = e.VariantOf != null ? entries.FirstOrDefault(x => x.Type == e.VariantOf && x.MenuPath == null)?.Name ?? e.VariantOf.Name : null,
                decor = e.Visual, entry = e,
            }).Concat(OtherTools(entries).Select(t => new TypeRow
            {
                name = t.info.DisplayName, group = t.info.Category, pack = string.IsNullOrEmpty(t.info.Pack) ? SimuLeanPacks.Core : t.info.Pack,
                component = t.type.Name, description = t.info.Description,
            })).ToList();
            string key = (pack ?? "").Trim();
            if (string.Equals(key, "all", StringComparison.OrdinalIgnoreCase)) return Listing(rows, null, "all", offset);
            if (key.Length > 0)
            {
                bool Is(string v) => string.Equals(v, key, StringComparison.OrdinalIgnoreCase);
                var chosen = rows.Where(r => Is(r.pack)).ToList();
                if (chosen.Count == 0) chosen = rows.Where(r => Is(r.group) || Is(r.module) || Is(r.role)).ToList();
                if (chosen.Count == 0)
                {
                    var options = rows.Select(r => r.pack).Concat(rows.Select(r => r.group)).Concat(rows.Select(r => r.module)).Concat(rows.Select(r => r.role))
                                      .Where(x => !string.IsNullOrEmpty(x)).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
                    throw new ArgumentException($"pack: no pack, group, module or role '{pack}'." + SimuLean.Serialization.NameSuggestions.DidYouMean(key, options) +
                                                $" Options: all, {string.Join(", ", options)}.");
                }
                PresetSummaries(chosen);
                return Listing(chosen, key, key, offset);
            }
            var core = rows.Where(r => r.pack == SimuLeanPacks.Core && !r.decor).ToList();
            var packs = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var g in rows.Where(r => r.pack != SimuLeanPacks.Core).GroupBy(r => r.pack))
            {
                var names = g.Where(r => !r.decor).Select(r => r.name).ToList();
                int decor = g.Count(r => r.decor);
                packs[g.Key] = $"{g.Count()} entries{(decor > 0 ? $" ({decor} decoration)" : "")}" +
                               (LibraryModels.IsInstalled(g.Key) ? "" : $" — not installed, its presets need it (simulean_packs action=install pack={g.Key})") + ": " +
                               string.Join(", ", names.Take(10)) + (names.Count > 10 ? ", …" : "");
            }
            var coreDecor = rows.Where(r => r.pack == SimuLeanPacks.Core && r.decor).Select(r => r.name).ToList();
            if (coreDecor.Count > 0) packs["Core decoration"] = $"{coreDecor.Count} entries: {string.Join(", ", coreDecor)}";
            return new
            {
                types = core, packs,
                more = "pack=<name> lists a pack (or a group / module / role: pack=Presets, pack=Templates), pack=all every entry; type=<name> describes one " +
                       "(any spelling; a preset's variantOf is the type whose fields it sets).",
            };
        }

        /// <summary>A listing of <c>simulean_types</c> (<c>pack=all</c>, a pack, a group) from entry <paramref name="offset"/>:
        /// whole when it fits in <see cref="MaxAnswer"/>; else its first rows whole and the others by name, pack and group,
        /// with a note that says how to read them (a pack or a group at a time, a type by name) and <c>next</c>, the arguments
        /// of the page that lists whole the first entry this one gave by name — walked to the end, every entry whole.</summary>
        private static object Listing(List<TypeRow> all, string pack, string asked, int offset)
        {
            if (offset >= all.Count && offset > 0)
                throw new ArgumentException($"offset: {offset} — the listing has {all.Count} entries (0 to {all.Count - 1}).");
            // a module that repeats the pack (a sector pack's presets) says nothing more: left out, it still filters
            foreach (var r in all) if (r.module != null && r.module == r.pack) r.module = null;
            var rows = offset > 0 ? all.Skip(offset).ToList() : all;
            var answer = new Dictionary<string, object>();
            if (pack != null) answer["pack"] = pack;
            if (offset > 0) answer["note"] = $"entries {offset + 1} to {all.Count} of {all.Count}.";
            answer["types"] = rows;
            // the reply adds its errors and warnings arrays (AgentReply.With): the listing leaves room for them
            int limit = MaxAnswer - 64;
            if (AnswerSize(answer) <= limit) return answer;
            var listed = new List<object>();
            var brief = new List<string>();
            int size = 0, room = MaxAnswer - 2000;   // the note and the brief rows
            foreach (var r in rows)
            {
                // as it stands in the answer: each line indented two levels deeper than the row alone, and its separator
                string alone = Newtonsoft.Json.JsonConvert.SerializeObject(r, Newtonsoft.Json.Formatting.Indented);
                int length = alone.Length + 4 * (alone.Count(c => c == '\n') + 1) + 2;
                if (brief.Count == 0 && size + length <= room) { size += length; listed.Add(r); continue; }
                listed.Add(Brief(r));
                brief.Add(r.name);
            }
            answer["types"] = listed;
            // the estimate never lets the cut answer pass the limit: the last whole rows go brief until it fits
            string More() => $"simulean_types pack={asked} offset={offset + rows.Count - brief.Count}";
            for (int i = rows.Count - brief.Count - 1; i > 0; i--)
            {
                answer["note"] = CutNote(brief.Count, all.Count, offset);
                answer["next"] = More();
                if (brief.Count > 0 && AnswerSize(answer) <= limit) break;
                listed[i] = Brief(rows[i]);
                brief.Insert(0, rows[i].name);
            }
            answer["note"] = CutNote(brief.Count, all.Count, offset);
            answer["next"] = More();
            return answer;
        }

        private static Dictionary<string, object> Brief(TypeRow r)
            => new Dictionary<string, object> { ["name"] = r.name, ["pack"] = r.pack, ["group"] = r.group };

        private static string CutNote(int brief, int all, int offset)
            => (offset > 0 ? $"from entry {offset + 1}: " : "") +
               $"{brief} of {all} entries by name, pack and group only (the whole list would pass ~{MaxAnswer / 1000} KB): " +
               "next lists them whole from the first of them, pack=<pack> or pack=<group> lists a pack whole, type=<name> describes one.";

        // ── what a preset places ───────────────────────────────

        // a preset's summary by its name, made once per editor session (placing it again gives the same values)
        private static readonly Dictionary<string, string> presetPlaces = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// Each preset row of a pack listing gets <c>places</c>: the element type it places and its key defaults —
        /// <c>Multi-Server · capacity 2 · delayStrategy Triangular~5~10~20</c> (the Healthcare pack listed names
        /// only). The preset is placed once in a temporary additive scene (closed without saving; the open scenes are not
        /// touched) and its element read; decoration and composite pathways (several elements) are left out, and nothing
        /// is placed in Play or while the scene cannot get a companion scene.
        /// </summary>
        private static void PresetSummaries(List<TypeRow> rows)
        {
            // a preset of a pack that is not installed is not placed to be read: it would show what it lacks
            var todo = rows.Where(r => r.entry != null && r.entry.MenuPath != null && !r.decor && r.entry.VariantOf != typeof(SElement)
                                       && !r.entry.NotInstalled).ToList();
            if (todo.Count == 0) return;
            foreach (var r in todo) if (presetPlaces.TryGetValue(r.name, out string s)) r.places = s;
            var missing = todo.Where(r => r.places == null && !presetPlaces.ContainsKey(r.name)).ToList();
            if (missing.Count == 0 || EditorApplication.isPlayingOrWillChangePlaymode) return;
            InCompanionScene(() =>
            {
                foreach (var r in missing)
                {
                    string summary = null;
                    try
                    {
                        var go = SimuLeanWindow.Place(r.entry, Vector3.zero);
                        var elements = go != null ? go.GetComponentsInChildren<SElement>(true) : new SElement[0];
                        var teams = go != null ? go.GetComponentsInChildren<UnityResourceTeam>(true) : new UnityResourceTeam[0];
                        if (elements.Length == 1) summary = PresetSummary(elements[0]);
                        else if (elements.Length == 0 && teams.Length == 1) summary = PresetSummary(teams[0]);
                        if (go != null) Object.DestroyImmediate(go.transform.root.gameObject);
                    }
                    catch (Exception) { summary = null; }
                    presetPlaces[r.name] = summary;
                    r.places = summary;
                }
            });
        }

        /// <summary>The elements and teams a preset of several objects places, each "name: summary" (read as
        /// <see cref="PresetSummaries"/> does); null when it cannot be placed now.</summary>
        private static (List<string> elements, List<string> teams) PresetParts(SimuLeanWindow.Entry entry)
        {
            List<string> elements = null, teams = null;
            if (entry.MenuPath == null || entry.NotInstalled || EditorApplication.isPlayingOrWillChangePlaymode) return (null, null);
            InCompanionScene(() =>
            {
                var go = SimuLeanWindow.Place(entry, Vector3.zero);
                if (go == null) return;
                elements = go.GetComponentsInChildren<SElement>(true).Select(e => $"{e.name}: {PresetSummary(e)}").ToList();
                teams = go.GetComponentsInChildren<UnityResourceTeam>(true).Select(t => $"{t.name}: {PresetSummary(t)}").ToList();
            });
            return (elements, teams);
        }

        // runs what places objects only to read them, in a temporary additive scene closed without saving (the open scenes and
        // the selection stay as they are); not run while the active scene is untitled, which cannot have an untitled companion
        private static void InCompanionScene(Action read)
        {
            var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(active.path)) return;
            var selection = Selection.objects;
            UnityEngine.SceneManagement.Scene temp = default;
            bool log = Debug.unityLogger.logEnabled;
            try
            {
                temp = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(temp);
                Debug.unityLogger.logEnabled = false;
                read();
            }
            finally
            {
                Debug.unityLogger.logEnabled = log;
                if (temp.IsValid())
                {
                    if (active.IsValid()) UnityEngine.SceneManagement.SceneManager.SetActiveScene(active);
                    EditorSceneManager.CloseScene(temp, true);
                }
                Selection.objects = selection;
            }
        }

        // a team preset: its members, travel and speed
        private static string PresetSummary(UnityResourceTeam t)
            => Tidy($"Resource Team · members {t.members.Count} · travel {t.travel} · speed {t.speed.ToString(CultureInfo.InvariantCulture)} ({t.units})");

        // float fields read as doubles (0.10000000149011612): shown with 7 significant digits
        private static string Tidy(string text)
            => System.Text.RegularExpressions.Regex.Replace(text, @"\d+\.\d{8,}", m =>
                double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v.ToString("G7", CultureInfo.InvariantCulture) : m.Value);

        // the element's type (its Library name) and its key settings: capacity, its time / arrivals as a distribution text
        private static string PresetSummary(SElement e)
        {
            var entry = SimuLeanWindow.CollectEntries().FirstOrDefault(x => x.Type == e.GetType() && x.MenuPath == null);
            var parts = new List<string> { entry?.Name ?? e.GetType().Name };
            var fields = Collapsed(Fields(e));
            foreach (string key in new[] { "mode", "capacity", "delayStrategy", "interArrivalDistribution", "processingTime" })
            {
                var f = fields.FirstOrDefault(x => x.path == key);
                if (f != null && !string.IsNullOrEmpty(f.value)) parts.Add(key + " " + f.value);
            }
            if (e.processBy != null && e.processBy.IsUsed && e is IProcessResourceUser)
                parts.Add("processBy " + (e.processBy.EffectiveTeam != null ? e.processBy.EffectiveTeam.name : "?"));
            return Tidy(string.Join(" · ", parts));
        }

        private static object TypesOf(string type, string detail = "compact", string fields = "")
        {
            var entries = SimuLeanWindow.CollectEntries();
            var entry = TryFindEntry(entries, type);
            if (entry == null)
            {
                var tool = FindTool(type, entries);
                entry = new SimuLeanWindow.Entry { Name = tool.info.DisplayName, Description = tool.info.Description, Type = tool.type, PrefabPath = "" };
            }
            if (entry.Type == null)
            {
                // a preset of one element type: that type's fields (the preset only sets some of their values)
                var baseEntry = entry.VariantOf != null && entry.VariantOf != typeof(SElement)
                    ? entries.FirstOrDefault(x => x.Type == entry.VariantOf && x.MenuPath == null) : null;
                if (baseEntry == null)
                {
                    var (elements, teams) = PresetParts(entry);
                    return new
                    {
                        name = entry.Name, description = entry.Description, elements, teams,
                        note = elements != null ? "A preset of several objects: these are its elements and teams, with the names they get when free (simulean_add_element " +
                                                  "answers those given); simulean_params on a placed one gives its values."
                                                : "A preset: place it and inspect the objects it creates.",
                    };
                }
                var fieldsOfBase = (Dictionary<string, object>)TypesOf(baseEntry.Name, detail, fields);
                var preset = new Dictionary<string, object>
                {
                    ["name"] = entry.Name, ["description"] = entry.Description, ["variantOf"] = baseEntry.Name,
                    ["note"] = $"A preset of {baseEntry.Name}: these are its fields with the {baseEntry.Name} Library defaults; the preset " +
                               "sets some of them (simulean_types pack=… lists what it places; simulean_params on the placed object gives its values).",
                };
                foreach (var kv in fieldsOfBase) if (kv.Key != "name" && kv.Key != "description") preset[kv.Key] = kv.Value;
                return preset;
            }
            // a throwaway instance (hidden, never saved) gives the values the Library places: its prefab's when it has one
            // (a fresh component's defaults are not what the Library puts in the scene)
            var prefab = entry.HasPrefab ? AssetDatabase.LoadAssetAtPath<GameObject>(entry.PrefabPath) : null;
            var holder = prefab != null ? Object.Instantiate(prefab) : new GameObject("simulean_types");
            holder.hideFlags = HideFlags.HideAndDontSave;
            bool log = Debug.unityLogger.logEnabled;
            try
            {
                var c = holder.GetComponent(entry.Type) ?? holder.AddComponent(entry.Type);
                Debug.unityLogger.logEnabled = false;          // extraction warnings of an empty element
                var answer = new Dictionary<string, object> { ["name"] = entry.Name, ["component"] = entry.Type.Name, ["description"] = entry.Description };
                foreach (var kv in FieldsView(c, null, detail, fields)) answer[kv.Key] = kv.Value;
                var catalog = CatalogUnder(CatalogOf(holder, c, out var texts, out var structural), fields);
                answer["catalog"] = catalog;
                answer["textFactors"] = TextFactorsUnder(texts, fields);
                answer["structural"] = structural.Where(catalog.ContainsKey).ToList();
                return answer;
            }
            finally
            {
                Debug.unityLogger.logEnabled = log;
                Object.DestroyImmediate(holder);
            }
        }

        [CliCommand("simulean_params", "An element's (or tool's) fields with their values — the keys simulean_set writes —, the keys " +
                                       "of every distribution, the fields of its lists' items and its catalog keys (the parameters a study " +
                                       "varies; textFactors: the text settings, varied by the texts given, with their current text; structural: the catalog keys " +
                                       "no study can vary — names, references, tables). Compact by default: the groups every element shares are listed only where changed " +
                                       "(detail=full or fields=<group> lists them).", Tags = new[] { Tag })]
        public static object Params([CliArg("object", "The element or tool (GameObject name or hierarchy path).", Required = true)] string @object,
                                    [CliArg("detail", "Fields shown: " + DetailHelp + ".")] string detail = "compact",
                                    [CliArg("fields", "Only the fields and catalog keys under these paths, comma-separated (e.g. 'processBy,outputStrategy'); " +
                                                      "a list item whole by its index, 'stations[3]', or one of its fields, 'stations[3].vehicleSocket' " +
                                                      "(a list's own line cuts its items short).")] string fields = "")
            => AgentReply.Of(() => ParamsOf(@object, detail, fields));

        private static object ParamsOf(string element, string detail = "compact", string fields = "")
        {
            var go = FindObject(element);
            var c = SimuLeanComponent(go);
            var answer = new Dictionary<string, object> { ["object"] = go.name, ["path"] = PathOf(go.transform), ["component"] = c.GetType().Name };
            // a fresh component of its type: the shared fields at their defaults are left out of a compact answer
            var holder = new GameObject("simulean_params") { hideFlags = HideFlags.HideAndDontSave };
            bool log = Debug.unityLogger.logEnabled;
            try
            {
                Debug.unityLogger.logEnabled = false;
                var fresh = holder.AddComponent(c.GetType());
                Debug.unityLogger.logEnabled = log;
                foreach (var kv in FieldsView(c, fresh, detail, fields)) answer[kv.Key] = kv.Value;
            }
            finally
            {
                Debug.unityLogger.logEnabled = log;
                Object.DestroyImmediate(holder);
            }
            var catalog = CatalogUnder(CatalogOf(null, c, out var texts, out var structural), fields);
            answer["catalog"] = catalog;
            answer["textFactors"] = TextFactorsUnder(texts, fields);
            // the catalog keys a study can never vary (names, references, tables): listed apart, so they are not taken for factors
            answer["structural"] = structural.Where(catalog.ContainsKey).ToList();
            return answer;
        }

        // ── building ─────────────────────────────────────────────────────────

        [CliCommand("simulean_add_element", "Place a Library entry (element, tool or preset) in the open scene, as the SimuLean " +
                                            "window does. A preset of several parts gives its name to them ('L9' → 'L9 Machine') and is moved, renamed and " +
                                            "removed by it. Undoable.", Tags = new[] { Tag })]
        public static object AddElement(
            [CliArg("type", "A Library name or component type (simulean_types).", Required = true)] string type,
            [CliArg("name", "GameObject name (empty = the Library's, made unique); the parts of a preset carry it in place of the preset's own.")] string name = "",
            [CliArg("x", "World X (x, y, z all 0 = not given: a List, Downtime or Reaction then goes beside the model, in a row behind it).")] float x = 0, [CliArg("y", "World Y.")] float y = 0, [CliArg("z", "World Z.")] float z = 0,
            [CliArg("parent", "Parent GameObject (name or path); empty = its hierarchy group.")] string parent = "",
            [CliArg("itemView", "A Delay's drawing (view only, results unchanged): Conveyor — its items travel along a path through its " +
                                "own model (its pieces' Path_n in piece order, then conveyor.waypoints), turning on its turntables; " +
                                "empty = its layout. Changed later with simulean_set key=itemView.")] string itemView = "",
            [CliArg("route", "A conveyor lane (type=Conveyor) along this centre line 'x,z;x,z;…' (world metres, on the floor at y; " +
                             "x / z are not used): one lane whose bed is shaped by it — a straight per segment and an arc at each " +
                             "point that turns (radius 1.8 lane widths, at least 0.8 m) —, roller top 0.85 m, the lane's exit at the " +
                             "last point and its length the centre line's.")] string route = "",
            [CliArg("laneWidth", "With route: the lane's width in metres (0 = 0.76, a carton lane; 0.56 a tote lane).")] float laneWidth = 0)
            => AgentReply.Of(() => AddElementOf(type, name, x, y, z, parent, itemView, route, laneWidth));

        // given: the caller knows that a position was given, so 0, 0, 0 is the origin and not "none" (an operation of an apply)
        private static object AddElementOf(string type, string name, float x, float y, float z, string parent, string itemView = "",
                                           string route = "", float laneWidth = 0, bool given = false)
        {
            if (!IsGiven(route) && laneWidth != 0) throw new ArgumentException("laneWidth: only with route= (a conveyor lane along a centre line).");
            if (laneWidth < 0) throw new ArgumentException($"laneWidth: {laneWidth} — a width in metres (0.76 carton, 0.56 tote).");
            var entries = SimuLeanWindow.CollectEntries();
            Transform under = string.IsNullOrEmpty(parent) ? null : FindObject(parent).transform;
            if (!string.IsNullOrEmpty(name)) EnsureFreeName(name);          // before anything is placed
            if (IsGiven(itemView)) ParseItemView(itemView);
            GameObject go;
            string placedAt = null;
            var found = TryFindEntry(entries, type);
            if (IsGiven(itemView) && (found == null || (found.Type != null && !typeof(UnityDelay).IsAssignableFrom(found.Type))))
                throw new ArgumentException($"itemView chooses how a Delay draws its items: '{type}' is not a Delay (nothing placed).");
            if (NotPlaceable(found) is string notInstalled) throw new InvalidOperationException(notInstalled);
            if (found is SimuLeanWindow.Entry entry)
                go = SimuLeanWindow.Place(entry, new Vector3(x, y, z), under)
                     ?? throw new InvalidOperationException($"'{entry.Name}' could not be placed.");
            else
                go = PlaceTool(FindTool(type, entries), new Vector3(x, y, z), under);
            // a list / downtime / reaction without a position: beside the model, not at the origin on an element
            if (!given && x == 0 && y == 0 && z == 0 && go.GetComponent<SElement>() == null && go.transform.position == Vector3.zero
                && go.GetComponents<MonoBehaviour>().Any(c => c != null && ModelLayout.IsMarkerTool(c.GetType())))
            {
                go.transform.position = ModelLayout.FreeSpotForTool(go);
                placedAt = "no position given: beside the model, behind it (+Z), in a row with the other lists, downtimes and " +
                           "reactions (its place does not change a run; move it with x / z, and to the origin itself with simulean_move x=0 z=0)";
            }
            // the parts of a preset carry the name given in place of its own; a room's keep theirs
            if (!string.IsNullOrEmpty(name) && found != null && !IsRoom(go)) SimuLeanEditCommands.NamePlaced(go, found.Name, name);
            // the Library makes a name unique among its siblings only: an element in another group may carry it already
            string wanted = string.IsNullOrEmpty(name) ? (IsTaken(go.name, go) ? FreeName(go.name, go) : null) : name;
            if (wanted != null && wanted != go.name)
            {
                Undo.RegisterCompleteObjectUndo(go, "Rename " + wanted);
                go.name = wanted;
            }
            // a room's own element and team too: three boxes left three teams called Doctors, and no command could name one
            if (IsRoom(go))
                foreach (var part in PartsOf(go))
                    if (IsTaken(part.name, part.gameObject))
                    {
                        Undo.RegisterCompleteObjectUndo(part.gameObject, "Rename " + part.name);
                        part.gameObject.name = FreeName(part.name, part.gameObject);
                    }
            if (IsGiven(itemView)) ApplyItemView(go, itemView);
            if (IsGiven(route))
            {
                var lane = go.GetComponent<UnityLengthLimitedQueue>();
                if (lane == null || ConveyorLayout.StraightOf(lane) == null)
                {
                    Undo.DestroyObjectImmediate(go);
                    throw new ArgumentException($"route lays a conveyor lane: type=Conveyor ('{type}' is not one; nothing placed).");
                }
                object laid;
                try { laid = ConveyorRoute.LayRoute(lane, route, laneWidth, y); }
                catch
                {
                    // a refused route places nothing
                    Undo.DestroyObjectImmediate(go);
                    throw;
                }
                EditorSceneManager.MarkSceneDirty(go.scene);
                return new { name = go.name, path = PathOf(go.transform), component = nameof(UnityLengthLimitedQueue), route = laid };
            }
            EditorSceneManager.MarkSceneDirty(go.scene);
            return Describe(go, placedAt);
        }

        /// <summary>Where a wall of the building kit runs from its place, which is its start: "its start: it runs 24 m along
        /// its own +X, to [24, 0]" (world x, z).</summary>
        internal static string WallRun(UnityModularWall wall)
        {
            var t = wall.transform;
            Vector3 end = t.TransformPoint(new Vector3(wall.length, 0f, 0f));
            return $"its place is its start: it runs {M(wall.length)} m along its own +X, to {Xz(end)}";
        }

        [CliCommand("simulean_place_model", "Place a 3D model of the library (decoration: furniture, beds, walls…) in the open scene: " +
                                            "a model folder name (e.g. HospitalBed), a file under it (WaitingChairs/Seat_Table) or an asset " +
                                            "path (.fbx / .prefab); asset=Marker places an empty named point instead (a path waypoint, an item position, " +
                                            "a camera target); asset=Box a coloured placeholder box (box='L,W,H' m, colour=, name=) standing " +
                                            "in for a model not imported yet, and instead=<name> later puts a model in the place of every placed " +
                                            "object of that name (its position, turn, parent and name kept). " +
                                            "Empty asset = the list of library models. At x / y / z, or beside an " +
                                            "object (near= side= gap= align=, in its own frame, turned with it); count= copies in a row " +
                                            "(along that side, else along the model's own X) step= m apart. Answers what was placed (a row: the " +
                                            "count and the first 20 copies; detail=full all) and the layout's problems naming it. action=dress " +
                                            "dresses the scene round the model by kits instead (kits=floor,building,cranes,markings,decor,lighting; " +
                                            "default floor,cranes,markings,decor): the floor fitted with margin= m, a hall with doors at the " +
                                            "sources and exits (height=; or of the size hall= at origin= with the doors= listed), columns under a crane runway that has none, area zones and the walkway, " +
                                            "the packs' decoration by role, a sun — tagged as generated, so dressing again keeps what is as " +
                                            "planned and follows a re-layout, clear=true removes it (never what was placed by hand), " +
                                            "objects= dresses a part, preview=true changes nothing; it answers a line per kit and the problems " +
                                            "left. Undoable as one step. action=check reads a model as text instead, placing nothing: a library " +
                                            "model (asset=) or a placed object (object=) — its size L × W × H, the pivot, triangles and renderers " +
                                            "per LOD with the LODGroup's heights, each material's shader and assigned maps, and its named sockets " +
                                            "(child transforms) with their offsets.", Tags = new[] { Tag })]
        public static object PlaceModel(
            [CliArg("asset", "Library 3D asset (folder, folder/file) or asset path; Marker = an empty named point; Box = a placeholder box " +
                             "(box=, colour=); empty = list them.")] string asset = "",
            [CliArg("name", "GameObject name (empty = the model's; a row's copies get ' 1', ' 2'…).")] string name = "",
            [CliArg("x", "World X.")] float x = 0, [CliArg("y", "World Y.")] float y = 0, [CliArg("z", "World Z.")] float z = 0,
            [CliArg("rotY", "Rotation about the vertical axis (degrees; with near: from the near object's turn).")] float rotY = 0,
            [CliArg("scale", "Uniform scale.")] float scale = 1,
            [CliArg("parent", "Parent GameObject (name or path); empty = a root 'Decor' group.")] string parent = "",
            [CliArg("near", "Place it beside this object instead of at x / z (name or path): its footprint on side= of the other's, gap= m clear.")] string near = "",
            [CliArg("side", "With near: front, back, left, right, upstream or downstream, in the near object's own frame (front = its −Z, " +
                            "where its front faces; back = +Z; upstream = left = −X; downstream = right = +X).")] string side = "",
            [CliArg("gap", "With near: the clear distance between the two footprints (m; empty = 1, an aisle; 0 = touching; negative = into it).")] string gap = "",
            [CliArg("align", "With near: how it (or the row) lines up along that side — center (default); upstream / downstream in front " +
                             "or behind; front / back beside an end.")] string align = "",
            [CliArg("count", "Copies in a row (default 1): along the near object's side, else along the model's own X (rotY).")] int count = 1,
            [CliArg("step", "With count: metres between the copies' centres (empty = their own size along the row: side by side).")] string step = "",
            [CliArg("along", "With count and no near: the model's own axis the row runs along — x (default) or z (the kit pieces — " +
                             "building, conveyors, process lines — tile along their own Z).")] string along = "",
            [CliArg("detail", "full = a row's every copy (default: the first 20); with action=dress every object made.")] string detail = "",
            [CliArg("action", "dress = dress the scene round the model by kits (no asset); check = read a model as text (asset= or object=), " +
                              "placing nothing; empty = place one model (or a row).")] string action = "",
            [CliArg("kits", "With action=dress: floor, building, cranes, markings, decor, lighting, all (comma-separated; empty = " +
                            "floor,cranes,markings,decor; with objects=: markings,decor).")] string kits = "",
            [CliArg("margin", "With action=dress: metres the floor leaves round the model (round the hall with kits=building) and the hall " +
                              "round the model (at least 1.5; empty = 3).")] string margin = "",
            [CliArg("height", "With action=dress kits=building: the hall's wall height in metres (4–25; empty = 8.18, higher over a crane).")] string height = "",
            [CliArg("objects", "With action=dress: the part dressed 'A;B' (elements or groups) — its markings and decoration only.")] string objects = "",
            [CliArg("clear", "With action=dress: remove the dressing of the kits (all of it with no kits=; the floor back to its size), " +
                             "never objects placed by hand.")] bool clear = false,
            [CliArg("preview", "With action=dress: answer what it would make, remove and keep, and change nothing.")] bool preview = false,
            [CliArg("roofBeams", "With action=dress kits=building: the roof beams over the frames (false = none: a hall seen from above, " +
                                 "the overview of a demo).")] bool roofBeams = true,
            [CliArg("object", "With action=check: a placed object to read (name or path) instead of a library asset.")] string @object = "",
            [CliArg("box", "With asset=Box: the placeholder box's size 'L,W,H' in metres (length along its X, width along its Z, height), " +
                           "its pivot at its bottom centre, e.g. '1.2,1.2,2.2'.")] string box = "",
            [CliArg("colour", "With asset=Box: its colour, '#RRGGBB' or a name (red, yellow, grey…; empty = light grey).")] string colour = "",
            [CliArg("instead", "The placed objects of this name (decoration, project prefabs, placeholder boxes; Name#n one of them) the " +
                               "model takes the place of: each replaced at its position, turn about the vertical, parent and name.")] string instead = "",
            [CliArg("hall", "With action=dress kits=building: the hall's inside size 'X,Z' in metres instead of fitted round the model " +
                            "(rounded up to the kit's 2 m cells), e.g. '60,40'.")] string hall = "",
            [CliArg("origin", "With hall=: the hall's south-west inside corner 'x,z' (world, m); empty = the hall centred on the model.")] string origin = "",
            [CliArg("doors", "With action=dress kits=building: the hall's doors instead of one at each source and exit — 'wall:position[:type]' " +
                             "separated by ';': wall south / east / north / west, position the door's centre along it (world X on south / " +
                             "north, Z on east / west), type sectional or dock (4 m, default) or personnel (2 m); none = no door. Doors snap " +
                             "to the wall's 2 m cells and keep a cell apart: dock doors 6 m apart at the closest.")] string doors = "",
            [CliArg("hiddenParts", "Parts of the placed model to hide, by name (any depth, a part's levels of detail with it), e.g. " +
                                   "'Roof,Glazing' — as a station's hiddenParts; kept in the scene (change it later with simulean_set " +
                                   "object=<placed> key=hiddenParts). With instead= the replaced objects' hidden parts are kept unless given.")] string hiddenParts = "")
            => AgentReply.Of(() => !string.IsNullOrWhiteSpace(action) && IsGiven(hiddenParts)
                    ? throw new ArgumentException("hiddenParts hides parts of the model placed: not with action= (a placed object's are set with " +
                                                  "simulean_set object=<placed> key=hiddenParts).")
                : IsCheck(action) ? CheckOf(asset, @object, name, x, y, z, rotY, scale, parent, near, count, kits, clear, preview)
                : IsGiven(@object) ? throw new ArgumentException("object= is read by action=check: a model is placed from asset=.")
                : string.IsNullOrWhiteSpace(action) && (IsGiven(hall) || IsGiven(origin) || IsGiven(doors))
                    ? throw new ArgumentException("hall / origin / doors shape the dressing's hall: give action=dress kits=building too.")
                : !string.IsNullOrWhiteSpace(action) && (IsGiven(box) || IsGiven(colour) || IsGiven(instead))
                    ? throw new ArgumentException("box / colour / instead place one model (asset=Box, or a model instead of placed objects): not with action=.")
                : string.IsNullOrWhiteSpace(action)
                ? (IsGiven(kits) || IsGiven(margin) || IsGiven(height) || IsGiven(objects) || clear || preview || !roofBeams
                    ? throw new ArgumentException("kits / margin / height / objects / clear / preview / roofBeams dress the scene: give action=dress too.")
                    : IsGiven(instead) ? ReplaceOf(asset, instead, name, x, y, z, rotY, scale, parent, near, count, box, colour, hiddenParts)
                    : PlaceModelOf(asset, name, x, y, z, rotY, scale, parent, near, side, gap, align, count, step, detail, along, box, colour, hiddenParts))
                : IsGiven(along) ? throw new ArgumentException("along= runs a row of placed copies: not with action=dress.")
                : DressOf(action, asset, name, x, y, z, rotY, scale, parent, near, side, gap, align, count, step, detail, kits, margin, height,
                          objects, clear, preview, roofBeams, SceneDress.ParseHall(hall, origin, doors)));

        private static bool IsCheck(string action) => string.Equals(action?.Trim(), "check", StringComparison.OrdinalIgnoreCase);

        // simulean_place_model action=check: one model read as text (ModelCheck), nothing placed
        private static object CheckOf(string asset, string obj, string name, float x, float y, float z, float rotY, float scale, string parent,
                                      string near, int count, string kits, bool clear, bool preview)
        {
            var placing = new List<string>();
            if (IsGiven(name)) placing.Add("name");
            if (x != 0 || y != 0 || z != 0 || rotY != 0 || scale != 1) placing.Add("x / y / z / rotY / scale");
            if (IsGiven(parent) || IsGiven(near) || count != 1) placing.Add("parent / near / count");
            if (IsGiven(kits) || clear || preview) placing.Add("kits / clear / preview");
            if (placing.Count > 0)
                throw new ArgumentException($"action=check reads a model and places nothing: {string.Join(", ", placing)} — leave them out.");
            return ModelCheck.Of(asset, obj);
        }

        // simulean_place_model action=dress: its arguments checked together, then the dressing (SceneDress)
        private static object DressOf(string action, string asset, string name, float x, float y, float z, float rotY, float scale, string parent,
                                      string near, string side, string gap, string align, int count, string step, string detail,
                                      string kits, string margin, string height, string objects, bool clear, bool preview, bool roofBeams = true,
                                      SceneDress.HallPlan hallPlan = null)
        {
            if (!string.Equals(action.Trim(), "dress", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"action: '{action}' is not dress (empty = place one model).");
            var placing = new List<string>();
            if (IsGiven(asset)) placing.Add("asset");
            if (IsGiven(name)) placing.Add("name");
            if (x != 0 || y != 0 || z != 0) placing.Add("x / y / z");
            if (rotY != 0) placing.Add("rotY");
            if (scale != 1) placing.Add("scale");
            if (IsGiven(parent)) placing.Add("parent");
            if (IsGiven(near) || IsGiven(side) || IsGiven(gap) || IsGiven(align)) placing.Add("near / side / gap / align");
            if (count != 1 || IsGiven(step)) placing.Add("count / step");
            if (placing.Count > 0)
                throw new ArgumentException($"action=dress places by kits round the model: {string.Join(", ", placing)} place one model — leave them out.");
            string d = (detail ?? "").Trim().ToLowerInvariant();
            if (d.Length > 0 && d != "full" && d != "compact") throw new ArgumentException($"detail: '{detail}' is not full or compact.");
            if (clear && !IsGiven(kits)) kits = "all";
            return SceneDress.Dress(kits, margin, height, objects, clear, preview, d == "full", roofBeams, hallPlan);
        }

        /// <summary>The most copies one placement makes.</summary>
        internal const int MaxCopies = 200;

        private static object PlaceModelOf(string model, string name, float x, float y, float z, float rotY, float scale, string parent,
                                           string near = "", string side = "", string gap = "", string align = "", int count = 1, string step = "",
                                           string detail = "", string along = "", string box = "", string colour = "",
                                           string hiddenParts = "")
        {
            bool isBox = string.Equals(model?.Trim(), "Box", StringComparison.OrdinalIgnoreCase);
            if (IsGiven(hiddenParts) && (isBox || string.Equals(model?.Trim(), "Marker", StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("hiddenParts hides parts of a placed model: not of a Box or a Marker.");
            if (!isBox && (IsGiven(box) || IsGiven(colour)))
                throw new ArgumentException("box / colour size and colour a placeholder: give asset=Box too.");
            if (isBox)
            {
                if (IsGiven(near) || count != 1 || IsGiven(step) || IsGiven(along) || scale != 1)
                    throw new ArgumentException("asset=Box places one placeholder at x / y / z (rotY, parent): no near / count / step / along / scale " +
                                                "(its size is box=).");
                return PlaceBox(name, box, colour, x, y, z, rotY, parent);
            }
            if (string.IsNullOrWhiteSpace(model))
                return new { models = AssetDatabase.FindAssets("t:Model", LibraryModels.Roots().Select(r => r.TrimEnd('/')).ToArray())
                    .Select(AssetDatabase.GUIDToAssetPath).Select(LibraryModels.IdOf).Where(p => !LibraryModels.IsKept(p)).OrderBy(p => p).ToList() };
            // the combinations, before anything is placed
            bool Given(string t) => IsGiven(t);
            string d = (detail ?? "").Trim().ToLowerInvariant();
            if (d.Length > 0 && d != "full" && d != "compact") throw new ArgumentException($"detail: '{detail}' is not full or compact.");
            if (count < 1 || count > MaxCopies) throw new ArgumentException($"count: {count} — from 1 to {MaxCopies} copies.");
            if (Given(step) && count == 1) throw new ArgumentException("step= spaces the copies of a row: give count= (2 or more) too.");
            string axis = (along ?? "").Trim().ToLowerInvariant();
            if (axis.Length > 0 && axis != "x" && axis != "z") throw new ArgumentException($"along: '{along}' is x or z (the model's own axis).");
            if (axis.Length > 0 && (count == 1 || Given(near)))
                throw new ArgumentException("along= turns a row along the model's own axis: give count= (2 or more), and no near= (a row beside an object follows its side).");
            float stepValue = Given(step) ? LayoutArrange.Number(step, "step") : 0f;
            if (Given(step) && stepValue <= 0f) throw new ArgumentException($"step: {step} — metres between the copies' centres, more than 0.");
            var nearArgs = new[] { ("side", side), ("gap", gap), ("align", align) }.Where(a => Given(a.Item2)).Select(a => a.Item1).ToList();
            GameObject other = null;
            LayoutArrange.Side s = default;
            int al = 0;
            float g = 0f;
            if (Given(near))
            {
                if (x != 0 || z != 0) throw new ArgumentException("x / z or near=, not both: near= places it beside another object (y still sets its height).");
                other = FindObject(near);
                s = LayoutArrange.ParseSide(side);
                al = LayoutArrange.ParseAlign(align, s);
                g = Given(gap) ? LayoutArrange.Number(gap, "gap") : LayoutArrange.DefaultGap;
                TeamMemberPreviews.EnsureAll();
            }
            else if (nearArgs.Count > 0)
                throw new ArgumentException($"{string.Join(" / ", nearArgs)} place it beside another object: give near=<object> too (or x and z).");

            if (string.Equals(model?.Trim(), "Marker", StringComparison.OrdinalIgnoreCase)) return PlaceMarker(name, x, y, z, rotY, parent);
            var asset = LibraryModels.Load(model) ?? throw new ArgumentException($"No library model '{model}' (simulean_place_model without a model lists them)." + LibraryModels.DidYouMean(model));
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Place " + (Given(name) ? name : asset.name));
            Transform under = string.IsNullOrEmpty(parent) ? DecorGroup() : FindObject(parent).transform;
            float yaw = (other != null ? other.transform.eulerAngles.y : 0f) + rotY;
            var placed = new List<GameObject>();
            for (int k = 0; k < count; k++)
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, under != null ? under.gameObject.scene : EditorSceneManager.GetActiveScene());
                if (under != null) go.transform.SetParent(under, true);
                // the model's own root rotation / scale (a Z-up import turned about X) are kept, as the station models do
                go.transform.SetPositionAndRotation(new Vector3(x, y, z), Quaternion.Euler(0f, yaw, 0f) * asset.transform.localRotation);
                var size = asset.transform.localScale * (scale > 0 ? scale : 1f);
                if (under != null)
                {
                    // under a scaled parent (a queue's pad) the model keeps its own size in the world
                    var ps = under.lossyScale;
                    size = new Vector3(ps.x != 0 ? size.x / ps.x : size.x, ps.y != 0 ? size.y / ps.y : size.y, ps.z != 0 ? size.z / ps.z : size.z);
                }
                go.transform.localScale = size;
                if (!string.IsNullOrEmpty(name)) go.name = name;
                if (count > 1) go.name = $"{go.name} {k + 1}";
                Undo.RegisterCreatedObjectUndo(go, "Place " + go.name);
                placed.Add(go);
            }
            var hiddenWarning = IsGiven(hiddenParts) ? HideParts(placed, SplitList(hiddenParts).Select(Unquoted).ToList()) : null;
            // beside the near object (each copy where its place in the row puts it), or a row along the model's own X
            string said = null;
            if (other != null)
            {
                float st = count > 1 && stepValue <= 0f ? LayoutArrange.SizeAlong(placed[0], other, s) : stepValue;
                for (int k = 0; k < count; k++)
                {
                    var at = LayoutArrange.Beside(placed[k], other, s, g, al, k, count, st);
                    placed[k].transform.position = new Vector3(at.x, y, at.y);
                }
                said = LayoutArrange.Said(s, g, al, other.name) + (count > 1 ? $", a row of {count} {LayoutCheck.M(st)} m apart" : "");
            }
            else if (count > 1)
            {
                var dir3 = Quaternion.Euler(0f, rotY, 0f) * (axis == "z" ? Vector3.forward : Vector3.right);
                float st = stepValue <= 0f ? LayoutArrange.SizeAlong(placed[0], new Vector2(dir3.x, dir3.z)) : stepValue;
                for (int k = 0; k < count; k++) placed[k].transform.position = new Vector3(x, y, z) + dir3 * (k * st);
                said = $"a row of {count} along its own {(axis == "z" ? "Z" : "X")}, {LayoutCheck.M(st)} m apart";
            }
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(placed[0].scene);

            var answer = new Dictionary<string, object>();
            if (count == 1)
            {
                answer["name"] = placed[0].name;
                answer["path"] = PathOf(placed[0].transform);
            }
            else
            {
                answer["count"] = placed.Count;
                var rows = placed.Select(p => $"{p.name}: {LayoutCheck.M(p.transform.position.x)}, {LayoutCheck.M(p.transform.position.z)}").ToList();
                answer["placed"] = d == "full" ? rows : LayoutArrange.Capped(rows, LayoutArrange.MaxRows, "simulean_place_model … detail=full");
            }
            answer["asset"] = AssetDatabase.GetAssetPath(asset);
            if (other != null && count == 1)
                answer["at"] = new[] { (float)Math.Round(placed[0].transform.position.x, 2), (float)Math.Round(placed[0].transform.position.z, 2) };
            if (said != null) answer["where"] = said;
            if (IsGiven(hiddenParts)) answer[HiddenPartsKey] = placed[0].GetComponent<HiddenModelParts>().hiddenParts;
            if (hiddenWarning != null) answer["warnings"] = new List<string> { hiddenWarning };
            var problems = LayoutArrange.ProblemsOf(placed[0].scene, new HashSet<string>(placed.Select(p => p.name)));
            if (problems.Count > 0) answer["problems"] = problems;
            return answer;
        }

        /// <summary>The field naming the parts of a model to hide: a station model's and a placed model's
        /// (<see cref="HiddenModelParts"/>).</summary>
        internal const string HiddenPartsKey = "hiddenParts";

        // placed models with their named parts hidden (a HiddenModelParts each, kept in the scene); the warning for the names
        // that pick no part of them
        private static string HideParts(List<GameObject> placed, List<string> names)
        {
            string warning = null;
            foreach (var go in placed)
            {
                var hp = go.GetComponent<HiddenModelParts>() ?? Undo.AddComponent<HiddenModelParts>(go);
                Undo.RecordObject(hp, "Hidden model parts");
                hp.hiddenParts = new List<string>(ModelParts.Names(names));
                hp.Apply();
                warning = warning ?? ModelParts.UnmatchedWarning(go.name, go.transform, hp.hiddenParts);
            }
            return warning;
        }

        // model=Marker: an empty named point (a path waypoint, an item position, a camera target)
        private static object PlaceMarker(string name, float x, float y, float z, float rotY, string parent)
        {
            if (!IsGiven(name)) throw new ArgumentException("A marker needs a name (name=…): it is found by it.");
            Transform under = string.IsNullOrEmpty(parent) ? DecorGroup() : FindObject(parent).transform;
            var go = new GameObject(name.Trim());
            Undo.RegisterCreatedObjectUndo(go, "Place marker " + go.name);
            go.transform.SetParent(under, false);
            go.transform.SetPositionAndRotation(new Vector3(x, y, z), Quaternion.Euler(0f, rotY, 0f));
            go.AddComponent<SceneMarker>();
            EditorSceneManager.MarkSceneDirty(go.scene);
            return new { placed = go.name, marker = true, at = new[] { (float)Math.Round(x, 2), (float)Math.Round(y, 2), (float)Math.Round(z, 2) },
                         path = PathOf(go.transform), warnings = new List<string>() };
        }

        // asset=Box: a coloured box standing in for a model not imported yet (a PlaceholderBox), its pivot at its bottom centre
        internal static object PlaceBox(string name, string box, string colour, float x, float y, float z, float rotY, string parent)
        {
            if (!IsGiven(name)) throw new ArgumentException("A placeholder box needs a name (name=…): the real model replaces it by it (instead=).");
            var size = BoxSize(box);
            var tint = ColourOf(colour);
            Transform under = string.IsNullOrEmpty(parent) ? DecorGroup() : FindObject(parent).transform;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Place box " + name.Trim());
            var go = new GameObject(name.Trim());
            Undo.RegisterCreatedObjectUndo(go, "Place box " + go.name);
            go.transform.SetParent(under, false);
            go.transform.SetPositionAndRotation(new Vector3(x, y, z), Quaternion.Euler(0f, rotY, 0f));
            var holder = go.AddComponent<PlaceholderBox>();
            holder.size = size;
            holder.colour = tint;
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "Box";
            UnityEngine.Object.DestroyImmediate(cube.GetComponent<Collider>());
            cube.transform.SetParent(go.transform, false);
            cube.transform.localPosition = new Vector3(0f, size.y / 2f, 0f);
            cube.transform.localScale = size;
            var r = cube.GetComponent<MeshRenderer>();
            var mat = new Material(r.sharedMaterial) { name = name.Trim() + " (placeholder)", color = tint };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            r.sharedMaterial = mat;
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(go.scene);
            var answer = new Dictionary<string, object>
            {
                ["placed"] = go.name, ["placeholder"] = true,
                ["size"] = $"{LayoutCheck.M(size.x)} × {LayoutCheck.M(size.z)} × {LayoutCheck.M(size.y)} m",
                ["colour"] = "#" + ColorUtility.ToHtmlStringRGB(tint),
                ["at"] = new[] { (float)Math.Round(x, 2), (float)Math.Round(y, 2), (float)Math.Round(z, 2) },
                ["path"] = PathOf(go.transform),
                ["note"] = $"Replace it by the real model later: simulean_place_model asset=<model> instead={go.name}.",
            };
            var problems = LayoutArrange.ProblemsOf(go.scene, new HashSet<string> { go.name });
            if (problems.Count > 0) answer["problems"] = problems;
            return answer;
        }

        /// <summary>The turn about the vertical a placed object was given (degrees): a model's own root rotation (a Z-up import
        /// turned about X, kept when placed) taken out first, since its Euler angles hide the yaw.</summary>
        internal static float PlacedYaw(GameObject go)
        {
            var t = go.transform;
            if (PrefabUtility.IsOutermostPrefabInstanceRoot(go) && PrefabUtility.GetCorrespondingObjectFromSource(go) is GameObject src)
                return (t.rotation * Quaternion.Inverse(src.transform.localRotation)).eulerAngles.y;
            return t.eulerAngles.y;
        }

        /// <summary>A placeholder's size from 'L,W,H' (metres; length along X, width along Z, height), as (X, Y, Z).</summary>
        internal static Vector3 BoxSize(string box)
        {
            var parts = (box ?? "").Split(new[] { ',', ';', '×' }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).ToList();
            if (parts.Count != 3)
                throw new ArgumentException($"box: '{box}' — the size as 'L,W,H' in metres (length along its X, width along its Z, height), e.g. '1.2,1.2,2.2'.");
            var v = parts.Select(p => float.TryParse(p, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f) ? f : float.NaN).ToList();
            if (v.Any(f => float.IsNaN(f) || f <= 0f || f > 1000f))
                throw new ArgumentException($"box: '{box}' — three sizes in metres, each more than 0 (e.g. '1.2,1.2,2.2').");
            return new Vector3(v[0], v[2], v[1]);
        }

        /// <summary>A colour from '#RRGGBB' (or #RGB, #RRGGBBAA) or a name Unity knows (red, yellow, grey…); empty = light grey.</summary>
        internal static Color ColourOf(string colour)
        {
            string c = (colour ?? "").Trim();
            if (c.Length == 0) return new Color(0.78f, 0.78f, 0.78f);
            if (ColorUtility.TryParseHtmlString(c, out var parsed) || ColorUtility.TryParseHtmlString("#" + c, out parsed)) return parsed;
            throw new ArgumentException($"colour: '{colour}' — '#RRGGBB' or a colour name (red, green, blue, yellow, orange, grey, white, black…).");
        }

        // instead=: the model put in the place of the placed objects of that name, each at its position, turn and parent
        private static object ReplaceOf(string model, string instead, string name, float x, float y, float z, float rotY, float scale, string parent,
                                        string near, int count, string box, string colour, string hiddenParts = "")
        {
            if (string.Equals(model?.Trim(), "Box", StringComparison.OrdinalIgnoreCase) || string.Equals(model?.Trim(), "Marker", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("instead= puts a model in the place of placed objects: asset= a library model or a prefab / model path, not Box or Marker.");
            var placing = new List<string>();
            if (IsGiven(name)) placing.Add("name");
            if (x != 0 || y != 0 || z != 0 || rotY != 0) placing.Add("x / y / z / rotY");
            if (IsGiven(parent) || IsGiven(near) || count != 1) placing.Add("parent / near / count");
            if (IsGiven(box) || IsGiven(colour)) placing.Add("box / colour");
            if (placing.Count > 0)
                throw new ArgumentException($"instead= keeps each replaced object's place, turn, parent and name: {string.Join(", ", placing)} — leave them out " +
                                            "(move it afterwards with simulean_move).");
            var asset = (IsGiven(model) ? LibraryModels.Load(model) : null) ?? throw new ArgumentException($"No library model '{model}' (simulean_place_model without an asset lists them)." + LibraryModels.DidYouMean(model));
            string key = instead.Trim();
            var scene = EditorSceneManager.GetActiveScene();
            List<GameObject> targets;
            if (System.Text.RegularExpressions.Regex.IsMatch(key, @"#\d+$") || key.Contains('/')) targets = new List<GameObject> { FindObject(key) };
            else
                targets = UnityCompat.FindAll<Transform>(true)
                    .Where(t => t != null && t.name == key && t.gameObject.scene == scene && !EditorUtility.IsPersistent(t))
                    .Select(t => t.gameObject).ToList();
            if (targets.Count == 0) throw new ArgumentException($"instead: no object '{key}' in the model's scene ({scene.name}).");
            var refused = targets.Where(g => !IsPlacedObject(g) || g.scene != scene).Select(g => PathOf(g.transform)).ToList();
            if (refused.Count > 0)
                throw new ArgumentException($"instead: {string.Join(", ", refused.Take(5))} {(refused.Count == 1 ? "is" : "are")} not decoration of the model's " +
                                            "scene (a placed model, project prefab, placeholder box or marker): nothing was replaced. An element keeps its own model.");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Replace " + key);
            var placed = new List<string>();
            var hiddenWarnings = new List<string>();
            foreach (var old in targets)
            {
                var t = old.transform;
                // the replaced object's hidden parts are kept (the new model may name its parts alike), unless given
                var hidden = IsGiven(hiddenParts) ? SplitList(hiddenParts).Select(Unquoted).ToList() : old.GetComponent<HiddenModelParts>()?.hiddenParts;
                var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, old.scene);
                Undo.RegisterCreatedObjectUndo(go, "Replace " + old.name);
                if (t.parent != null)
                {
                    go.transform.SetParent(t.parent, true);
                    go.transform.SetSiblingIndex(t.GetSiblingIndex());
                }
                // the model's own root rotation / scale kept, as a placed model's; its turn about the vertical the replaced one's
                go.transform.SetPositionAndRotation(t.position, Quaternion.Euler(0f, PlacedYaw(old), 0f) * asset.transform.localRotation);
                var size = asset.transform.localScale * (scale > 0 ? scale : 1f);
                if (t.parent != null)
                {
                    var ps = t.parent.lossyScale;
                    size = new Vector3(ps.x != 0 ? size.x / ps.x : size.x, ps.y != 0 ? size.y / ps.y : size.y, ps.z != 0 ? size.z / ps.z : size.z);
                }
                go.transform.localScale = size;
                go.name = old.name;
                if (hidden != null && hidden.Count > 0)
                {
                    string w = HideParts(new List<GameObject> { go }, new List<string>(hidden));
                    if (w != null) hiddenWarnings.Add(w);
                }
                Undo.DestroyObjectImmediate(old);
                placed.Add(PathOf(go.transform));
            }
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            var answer = new Dictionary<string, object>
            {
                ["replaced"] = placed.Count, ["asset"] = AssetDatabase.GetAssetPath(asset),
                ["objects"] = LayoutArrange.Capped(placed, LayoutArrange.MaxRows, "simulean_model section=layout"),
            };
            if (hiddenWarnings.Count > 0) answer["warnings"] = LayoutArrange.Capped(hiddenWarnings, LayoutArrange.MaxRows, "simulean_params object=<placed>");
            var problems = LayoutArrange.ProblemsOf(scene, new HashSet<string> { key });
            if (problems.Count > 0) answer["problems"] = problems;
            return answer;
        }

        /// <summary>Decoration the commands may move, remove and rename: a library model placed in the scene (an instance of
        /// a model under the library folder), a <see cref="SceneMarker"/> or a <see cref="PlaceholderBox"/> — never part of the
        /// model.</summary>
        internal static bool IsDecoration(GameObject go)
        {
            if (go == null || go.GetComponents<MonoBehaviour>().Any(IsSimuLean)) return false;
            if (go.GetComponent<SceneMarker>() != null || go.GetComponent<PlaceholderBox>() != null) return true;
            if (!PrefabUtility.IsAnyPrefabInstanceRoot(go)) return false;
            var source = PrefabUtility.GetCorrespondingObjectFromSource(go);
            string asset = source != null ? AssetDatabase.GetAssetPath(source) : null;
            return LibraryModels.IsLibraryPath(asset);
        }

        /// <summary>A scene object placed from a project prefab or model outside the library (a placeholder, a prefab of the
        /// scene's own folder): the outermost root of a prefab instance in an open scene whose source is an asset under
        /// <c>Assets/</c>, with no SimuLean component on it or under it. The commands remove, move and rename it as they do
        /// decoration; it does not count as decoration for the layout (a station's own prefab body stays its shape).</summary>
        internal static bool IsPlacedPrefab(GameObject go)
        {
            if (go == null || EditorUtility.IsPersistent(go) || !go.scene.IsValid()) return false;
            if (!PrefabUtility.IsOutermostPrefabInstanceRoot(go)) return false;
            if (go.GetComponentsInChildren<MonoBehaviour>(true).Any(IsSimuLean)) return false;
            string asset = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go);
            return !string.IsNullOrEmpty(asset) && asset.StartsWith("Assets/", StringComparison.Ordinal);
        }

        /// <summary>What simulean_remove / simulean_move / simulean_rename handle as decoration: <see cref="IsDecoration"/> or
        /// <see cref="IsPlacedPrefab"/>.</summary>
        internal static bool IsPlacedObject(GameObject go) => IsDecoration(go) || IsPlacedPrefab(go) || SceneIntegrity.IsMissingPrefab(go);

        private static Transform DecorGroup()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var existing = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Decor");
            if (existing != null) return existing.transform;
            var go = new GameObject("Decor");
            Undo.RegisterCreatedObjectUndo(go, "Create Decor");
            return go.transform;
        }

        [CliCommand("simulean_connect", "Connect two elements: 'to' is added to the Next Elements of 'from' (item flow). Two transport " +
                                        "nodes: a track of their network (paths of walking items and vehicles), both ways or oneWay. Two generated " +
                                        "conveyors (Conveyor lanes drawn by their own rollers, straight or shaped, and Transfers) are joined " +
                                        "where they meet (piece=): in line, a gap or overlap up to 3 m is closed by the lane before and a side " +
                                        "offset up to 0.1 m by moving the lane after onto the line; a heading change end to end gets a corner " +
                                        "Transfer where the centre lines meet, both lanes trimmed to its ports (piece=curve: an arc at the start " +
                                        "of 'to' instead); 'from' ending on the side of 'to' splits 'to' there around a side Transfer, a merge " +
                                        "('to' keeps its name upstream, its downstream part is '<to> 2'); 'to' starting on the side of 'from' " +
                                        "splits 'from' around a side Transfer, a divert (route it by the Transfer's outputStrategy); a lane to " +
                                        "or from a Transfer gets a port on a free side of it. Each lane's length becomes its drawn centre line " +
                                        "(the answer's lanes: before → after). Planned before anything changes: a joint that cannot be laid " +
                                        "refuses the connect with the reason; connecting again lays nothing more. Other elements are connected " +
                                        "only. Between two flow elements of the Continuous module the connection carries material (a pipe, " +
                                        "drawn from the outlet to the inlet), else items; ends that do not fit are refused with the reason " +
                                        "(items reach a flow only through a Flow Discharge, a flow becomes items through a Flow Batcher or Filler). Undoable.", Tags = new[] { Tag })]
        public static object Connect(
            [CliArg("from", "Upstream element (name or path).", Required = true)] string from,
            [CliArg("to", "Downstream element (name or path).", Required = true)] string to,
            [CliArg("piece", "Two conveyors: auto (default: the joint they need — a hand-over in line, a corner Transfer, a side " +
                             "Transfer, a port — or refused with the reason), none (connect only), curve (an arc at the start of 'to' " +
                             "instead of a corner Transfer) or transfer (a Transfer where one goes). An angled inlet is a side Transfer (merge is no longer a piece).")] string piece = "auto",
            [CliArg("laneWidth", "With a joint: the width in metres the lanes it joins are set to first; 0 = as they are.")] float laneWidth = 0,
            [CliArg("oneWay", "Two transport nodes: a track travelled only from 'from' to 'to' (default: both ways).")] bool oneWay = false)
            => AgentReply.Of(() => ConnectOf(from, to, piece, laneWidth, oneWay));

        private static object ConnectOf(string from, string to, string piece = "auto", float laneWidth = 0, bool oneWay = false)
        {
            // two transport nodes: a track of their network (the walking items' and vehicles' paths)
            var na = FindObject(from).GetComponent<UnityTransportNode>();
            var nb = FindObject(to).GetComponent<UnityTransportNode>();
            if (na != null && nb != null)
            {
                if (laneWidth != 0) throw new ArgumentException("laneWidth: only between conveyors (two transport nodes have no rollers).");
                return ConnectNodes(na, nb, oneWay);
            }
            if (oneWay) throw new ArgumentException("oneWay: only between two transport nodes (a connection of elements has one direction already).");
            var a = FindObject(from).GetComponent<SElement>() ?? throw new ArgumentException($"'{from}' is not a SimuLean element.");
            var b = FindObject(to).GetComponent<SElement>() ?? throw new ArgumentException($"'{to}' is not a SimuLean element.");
            if (a == b) throw new ArgumentException($"'{from}' cannot connect to itself.");
            if (!a.HasOutput) throw new ArgumentException($"'{a.name}' ({a.GetType().Name}) has no output: nothing leaves it.");
            if (!TakesConnections(b)) throw new ArgumentException($"'{b.name}' ({b.GetType().Name}) takes no input.");
            string refused = SElement.ConnectionRefusal(a, b);
            if (refused != null && !(a.nextElements != null && a.nextElements.Contains(b))) throw new ArgumentException(refused + " Nothing changed.");
            if (ConveyorJoiner.Handles(a, b)) return JoinOf(a, b, piece, laneWidth);
            var warnings = new List<string>();
            var choice = ConveyorJoiner.Parse(piece);
            // not two generated conveyors: a plain connection
            if (choice == ConveyorJoiner.Piece.Curve || choice == ConveyorJoiner.Piece.Transfer)
                throw new ArgumentException($"piece={piece.Trim().ToLowerInvariant()}: '{a.name}' and '{b.name}' are not two conveyors the joiner joins (lanes on " +
                                            "their own bed, or a lane and a Transfer). Nothing changed.");
            if (laneWidth != 0) throw new ArgumentException($"laneWidth: '{a.name}' and '{b.name}' are not two conveyors. Nothing changed.");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.RegisterCompleteObjectUndo(a, "Connect " + a.name);
            if (a.nextElements == null) a.nextElements = new List<SElement>();
            if (a.nextElements.Contains(b)) warnings.Add($"'{a.name}' already sends to '{b.name}': nothing changed.");
            else
            {
                a.nextElements.Add(b);
                if (b is UnityCombiner comb)   // as the Connect tool: connection order = input order (the first is the main)
                {
                    Undo.RegisterCompleteObjectUndo(comb, "Connect " + a.name);
                    comb.NoteConnected(a);
                    EditorUtility.SetDirty(comb);
                }
            }
            // as the editor's Connect tool: a connection replaces sending to a list (else Next Elements are not used)
            if (a.sendTo == SElement.SendMode.List)
            {
                warnings.Add($"'{a.name}' sent its items to list '{(a.pushToList != null ? a.pushToList.name : "")}': it now sends to its Next Elements.");
                a.sendTo = SElement.SendMode.Elements;
            }
            EditorUtility.SetDirty(a);
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(a.gameObject.scene);
            var answer = new Dictionary<string, object> { ["from"] = a.name, ["next"] = a.nextElements.Where(e => e != null).Select(e => e.name).ToList() };
            answer["warnings"] = warnings;
            return answer;
        }

        // two generated conveyors: the joiner's joint, planned before anything changes, laid in one undo step
        private static object JoinOf(SElement a, SElement b, string piece, float laneWidth)
        {
            var choice = ConveyorJoiner.Parse(piece);
            var joint = ConveyorJoiner.Plan(a, b, choice, laneWidth);   // refused whole: nothing changed
            var warnings = new List<string>();
            if (a.sendTo == SElement.SendMode.List)
                warnings.Add($"'{a.name}' sent its items to list '{(a.pushToList != null ? a.pushToList.name : "")}': it now sends to its Next Elements.");
            bool already = a.nextElements != null && a.nextElements.Contains(b);
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Dictionary<string, object> laid;
            try { laid = joint.Apply(); }
            catch
            {
                Undo.RevertAllDownToGroup(group);   // failed half-way: nothing changed
                ConveyorRoute.RebuildRollers(a.gameObject.scene);   // a revert restores the fields, not the meshes rebuilt from them
                throw;
            }
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(a.gameObject.scene);
            if (already && !joint.Lays) warnings.Add($"'{a.name}' already sends to '{b.name}': nothing changed.");
            var answer = new Dictionary<string, object> { ["from"] = a.name, ["next"] = a.nextElements.Where(e => e != null).Select(e => e.name).ToList() };
            if (choice != ConveyorJoiner.Piece.None) answer["conveyor"] = laid;
            answer["warnings"] = warnings;
            return answer;
        }

        /// <summary>Item flow can reach <paramref name="b"/> through an upstream's Next Elements: an element with an input, and the
        /// Combiner (no input strategy, but its inputs are the incoming connections;
        /// simulean_connect refused what Next Elements allows).</summary>
        internal static bool TakesConnections(SElement b) => b.TakesConnections;

        /// <summary>A key with list indices (<c>actions[1].kind</c>, a reaction's actions) as a serialized path
        /// (<c>actions.Array.data[1].kind</c>); each list grows to hold the index, the new items with their type's defaults.
        /// Null when a list is not there (or, with <paramref name="grow"/> false, an index is past its end).</summary>
        private static string ItemPath(SerializedObject so, string key, bool grow = true)
        {
            var m = System.Text.RegularExpressions.Regex.Matches(key, @"\[(\d+)\]");
            if (m.Count == 0) return key;
            var sb = new System.Text.StringBuilder();
            int at = 0;
            foreach (System.Text.RegularExpressions.Match x in m)
            {
                sb.Append(key, at, x.Index - at);
                var list = so.FindProperty(sb.ToString());
                if (list == null || !list.isArray) return null;
                int i = int.Parse(x.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                if (list.arraySize <= i)
                {
                    if (!grow) return null;
                    int old = list.arraySize;
                    list.arraySize = i + 1;
                    for (int j = old; j <= i; j++) ResetToDefaults(list.GetArrayElementAtIndex(j));
                }
                sb.Append(".Array.data[").Append(i).Append(']');
                at = x.Index + x.Length;
            }
            sb.Append(key, at, key.Length - at);
            return sb.ToString();
        }

        // a list item added by index starts from its type's field defaults, not from a zeroed item or a copy of the last
        // one (Unity's own growth): a reaction action added as 'actions[3].kind' must not inherit the colour, condition or
        // target of the action before it
        private static void ResetToDefaults(SerializedProperty item)
        {
            if (item.propertyType != SerializedPropertyType.Generic) return;
            var type = item.boxedValue?.GetType();
            if (type == null || type.GetConstructor(Type.EmptyTypes) == null) return;
            item.boxedValue = Activator.CreateInstance(type);
        }

        [CliCommand("simulean_set", "Set a field of an element or tool (simulean_params lists them): a name or path such as " +
                                    "'capacity', 'delayStrategy.constantValue', 'processBy.team' (object fields take a GameObject " +
                                    "name, or an asset path such as 'Assets/…/Doctor.prefab'), 'mode' (enums by name), lists comma-separated; a list item's " +
                                    "field as 'actions[0].kind' (an index past the end adds items), or items by id or pattern in place of the index: " +
                                    "'lanes[B0_S0_L0].node', 'lanes[B0_*].node' (* any text, ? one character, | alternatives; answers matched / items), or by a " +
                                    "field: 'edges[nodeA=In 1a.*].capacity' (an object field by its name; & between terms that must all hold); an element's user property as 'properties.NAME' " +
                                    "(created when missing; a number, or else a text). remove=true takes items out of a list instead (no value): the key's last " +
                                    "index chooses them — 'edges[3]', 'zones[Bridge*]', 'edges[nodeA=In 1a.*|nodeB=In 1a.*]' — and the answer lists them " +
                                    "(removed, items, left); a match of nothing is refused. An expression field is checked as it is set: a text that does not " +
                                    "parse, or reads a root / function its place does not serve, is refused; an element it names that the scene " +
                                    "does not have is a warning. Undoable.", Tags = new[] { Tag })]
        public static object Set(
            [CliArg("object", "The element or tool (GameObject name or hierarchy path).", Required = true)] string @object,
            [CliArg("key", "Field name or path.", Required = true)] string key,
            [CliArg("value", "The value as text (required unless remove); \"\" clears the field: an empty text or list, no object reference.")] string value = NoValue,
            [CliArg("remove", "true = take the list items the key's last index chooses out of the list (an index, an id or pattern, or field=pattern); no value.")] bool remove = false)
            => AgentReply.Of(() => !remove ? SetOf(@object, key, GivenValue(value))
                                   // remove takes no value: one given would be ignored silently
                                   : value != NoValue ? throw new ArgumentException("remove=true takes items out of a list: give no value.")
                                   : RemoveItemsOf(@object, key));

        /// <summary>The default of <c>simulean_set</c>'s <c>value</c>: the MCP server refuses an empty required argument, so
        /// <c>value</c> is optional and this marks it missing; an empty text (or null) is a value, the one that clears.
        /// Printable text: the Unity CLI drops from the MCP tool list a command whose schema default holds a control
        /// character, which would drop simulean_set.</summary>
        internal const string NoValue = "(no value)";

        private static string GivenValue(string value)
        {
            if (value == NoValue) throw new ArgumentException("value is required (value=\"\" clears the field).");
            return value ?? "";
        }

        /// <summary>The answer of <c>simulean_set</c> on one field (serialized as it is: the names and order are the answer's).</summary>
        private sealed class SetAnswer
        {
            public string @object;
            public string component;
            public string key;
            public string value;
            public string alsoSet;
            public List<string> ruleParameters;
            public string rebuilt;
            public List<string> warnings;
        }

        /// <param name="session">The <c>simulean_apply</c> the edit belongs to (its follow-ups wait for its end); null = a
        /// single edit.</param>
        private static object SetOf(string element, string key, string value, EditSession session = null)
        {
            var go = FindObject(element);
            if (key.StartsWith(PropertyRecords.Key + ".", StringComparison.Ordinal)) return SetProperty(go, key.Substring(PropertyRecords.Key.Length + 1), value);
            // list items chosen by their id: lanes[B0_*].node, lanes[B0_S0_L0].node, stops[*].node
            if (Selector.IsMatch(key)) return SetSelected(go, key, value, session);
            return SetField(go, key, value, session);
        }

        private static SetAnswer SetField(GameObject go, string key, string value, EditSession session)
        {
            foreach (var c in go.GetComponents<MonoBehaviour>().OrderBy(c => IsSimuLean(c) ? 0 : 1))
            {
                if (c == null) continue;
                var so = new SerializedObject(c);
                string path = ItemPath(so, key);
                var p = path != null ? so.FindProperty(path) : null;
                if (p == null) continue;
                Assign(p, value);
                if (c is StationModel) RefuseWhatIsNoModel(so, path);
                // (nothing reads a drawing's sizes before it is built with them: an element's settings are checked with the model)
                if (c is ModularAssetBehaviour || c is RobotCellFence) CheckLimits(go, c.GetType(), p);
                // a value whose switch is off is used from now on (transportBy.loadTime = 0 set without
                // overrideLoadTimes was not exported, so the rack's zero-handling warning could not be acknowledged)
                string switchedOn = SwitchOn(so, path);
                // an expression field is checked as it is entered: a syntax error refuses the edit, an unknown element warns
                var exprWarnings = new List<string>();
                var expr = Editor.ExpressionField.AttributeOf(c.GetType(), path);
                if (expr != null)
                    foreach (string text in Editor.ExpressionField.Texts(p))
                    {
                        var check = Editor.ExpressionField.Check(text, expr.Context, expr.Records, freshNames: SceneNameIndex.Active?.TakeChanged() ?? true);
                        if (check.Severity == Editor.ExpressionField.Severity.Error)
                            throw new ArgumentException($"'{go.name}'.{key}: '{text}' is not a valid expression: {check.Message}");
                        if (check.Severity != Editor.ExpressionField.Severity.Warning) continue;
                        if (session == null) { exprWarnings.Add($"'{go.name}'.{key}: {check.Message}"); continue; }
                        session.CheckReadsLater(go, () =>
                        {
                            // the text as it was set: a later edit of the same field is checked by itself
                            if (c == null || new SerializedObject(c).FindProperty(path) is not SerializedProperty now || !Editor.ExpressionField.Texts(now).Contains(text)) return null;
                            var again = Editor.ExpressionField.Check(text, expr.Context, expr.Records, freshNames: true);
                            return again.Severity == Editor.ExpressionField.Severity.Warning ? $"'{go.name}'.{key}: {again.Message}" : null;
                        });
                    }
                // a rule set: its parameters filled in and listed
                var ruleWarnings = new List<string>();
                var ruleParameters = FillRuleParameters(so, path, ruleWarnings);
                // the whole object first: a property-diff undo reverted in a simulean_apply that fails restored the object
                // references set by the previous command as none; the complete record restores them
                Undo.RegisterCompleteObjectUndo(c, "Set " + key);
                so.ApplyModifiedProperties();      // registers the undo
                EditorSceneManager.MarkSceneDirty(go.scene);
                // what the edit sets off (SimuLeanPostSetHooks): rebuilds first, the answer's own checks, then the hooks' checks
                var edit = new FieldEdit { Owner = go, Component = c, Key = key, Path = path, Expression = expr, Session = session };
                RunPostSetHooks(edit, rebuild: true);
                var warnings = new List<string> { InactiveDistributionWarning(new SerializedObject(c), key) };
                warnings.AddRange(exprWarnings);
                warnings.AddRange(ruleWarnings);
                RunPostSetHooks(edit, rebuild: false);
                warnings.AddRange(edit.Warnings);
                return new SetAnswer
                {
                    @object = go.name, component = c.GetType().Name, key = key, value =ValueOf(new SerializedObject(c).FindProperty(path)),
                    alsoSet = switchedOn != null ? switchedOn + " = true (the value is used)" : null,
                    ruleParameters = ruleParameters, rebuilt = edit.Rebuilt, warnings = warnings.Where(w => w != null).ToList(),
                };
            }
            // an element without a station model (a plain Multi-Server, a Queue…) gets one when its look is set
            if (go.GetComponent<SElement>() != null && go.GetComponent<StationModel>() == null
                && (StationModel.LookFields.Contains(key.Split('.')[0].Split('[')[0]) || key == nameof(StationModel.look)))
            {
                var added = Undo.AddComponent<StationModel>(go);
                try { return SetField(go, key, value, session); }
                catch { Undo.DestroyObjectImmediate(added); throw; }   // a value refused changes nothing
            }
            // a placed model (decoration, a placed prefab) hides parts as a station model does: its HiddenModelParts is added.
            // Only the station's own model (its Model child, which a rebuild replaces) takes its parts from the station; a kit
            // piece placed under a station is decoration that moves with it and keeps its own list (StationModel.hiddenParts)
            if (key.Split('.')[0].Split('[')[0] == HiddenPartsKey && go.GetComponent<HiddenModelParts>() == null)
            {
                var station = StationModel.OwnerOfModelPart(go.transform);
                if (station != null)
                    throw new ArgumentException($"'{go.name}' is part of the station model of '{station.name}': set hiddenParts on '{station.name}' " +
                                                "(its model is rebuilt with the parts hidden).");
                if (IsPlacedObject(go) && go.GetComponent<SceneMarker>() == null && go.GetComponent<PlaceholderBox>() == null)
                {
                    Undo.AddComponent<HiddenModelParts>(go);
                    return SetField(go, key, value, session);
                }
            }
            // an element's carrier (what its items ride on from it on): the view component is added when it is first set
            if (go.GetComponent<SElement>() != null && go.GetComponent<ItemCarrier>() == null
                && ItemCarrier.Fields.Contains(key.Split('.')[0].Split('[')[0]))
            {
                Undo.AddComponent<ItemCarrier>(go);
                return SetField(go, key, value, session);
            }
            var known = Fields(SimuLeanComponent(go)).Select(f => f.path).ToList();
            throw new ArgumentException($"'{go.name}' has no field '{key}'." + (FieldHint(key, known) ?? NameSuggestions.DidYouMean(key, known)) +
                                        $" Fields: {string.Join(", ", known)}.");
        }

        // Names other simulation tools give a field, which the did-you-mean (by spelling) cannot connect to SimuLean's.
        private static string FieldHint(string key, List<string> known)
        {
            string k = Normalised(key);
            if (known.Contains("capacity") && new[] { "servers", "numberofservers", "processquantity", "parallel", "slots", "machines", "size" }.Contains(k))
                return " The number of parallel slots (servers) is 'capacity'.";
            if (key.Trim().StartsWith("rule.", StringComparison.Ordinal))
                return " A rule's parameter is set in its site's list: outputStrategy.ruleParameters = 'FreeWeight = 0.5' (a routing rule; a Queue's " +
                       "release rule: ruleParameters; a team's: the team's ruleParameters) - rule.<Field> is a study factor's form.";
            if (key.Trim().StartsWith("plannerParameters.", StringComparison.Ordinal) && known.Contains("plannerParameters"))
            {
                string name = key.Trim().Substring("plannerParameters.".Length);
                return $" A planner's parameter is set in the team's list: key=plannerParameters value='{name} = 10' (the others in the list " +
                       $"stay) - team:<Team>.plannerParameters.{name} is a study factor's form.";
            }
            if (new[] { "x", "y", "z", "position", "pos", "location.x", "transform" }.Contains(key.Trim().ToLowerInvariant()))
                return " An element's place on the floor is not a field: move it with simulean_move object=… x=… z=… (or simulean_apply's " +
                       "'move'). The place changes a run only through travel: a Straight team walks between the elements' places (a Network " +
                       "team between its nodes).";
            return null;
        }

        // sendTo / receiveFrom name a mode; given the list itself, the mode is List and the list goes in its own field
        private static string ListModeHint(string path, string value)
        {
            string field = path == "sendTo" ? "pushToList" : path == "receiveFrom" ? "pullFromList" : null;
            if (field == null || string.IsNullOrWhiteSpace(value) || !UnityCompat.FindAll<UnitySimList>().Any(l => l != null && l.name == value.Trim())) return null;
            return $" '{value.Trim()}' is the list: set {path} = List and {field} = {value.Trim()}.";
        }

        // a list index that is not a number: an item id, a pattern (lanes[B0_*]) or a field match (edges[nodeA=In 1a.*])
        private static readonly System.Text.RegularExpressions.Regex Selector = new System.Text.RegularExpressions.Regex(@"\[(?!\d+\])([^\]]+)\]");

        /// <summary>The fields that name a list item, in the order looked for (a rack lane's <c>laneId</c>, a milk run stop's
        /// <c>name</c>…); a list of texts is matched by the texts, a list of objects by their names.</summary>
        private static readonly string[] ItemIdFields = { "laneId", "id", "name", "sku" };

        private static string ItemIdOf(SerializedProperty item)
        {
            if (item.propertyType == SerializedPropertyType.String) return item.stringValue;
            if (item.propertyType == SerializedPropertyType.ObjectReference) return item.objectReferenceValue != null ? item.objectReferenceValue.name : "";
            foreach (string f in ItemIdFields)
            {
                var p = item.FindPropertyRelative(f);
                if (p != null && p.propertyType == SerializedPropertyType.String) return p.stringValue;
            }
            return null;
        }

        /// <summary>An item as an answer names it: its id, else its first two object or text fields (a track's two nodes,
        /// 'In 1a.3 – In 1a.2'), else its index.</summary>
        private static string ItemLabel(SerializedProperty item, int index)
        {
            if (item.propertyType == SerializedPropertyType.ObjectReference && item.objectReferenceValue == null) return "none";
            string id = ItemIdOf(item);
            if (id != null) return id;
            var parts = new List<string>();
            foreach (var child in ItemFields(item))
            {
                string text = child.propertyType == SerializedPropertyType.ObjectReference ? (child.objectReferenceValue != null ? child.objectReferenceValue.name : "none")
                            : child.propertyType == SerializedPropertyType.String ? child.stringValue : null;
                if (!string.IsNullOrEmpty(text)) parts.Add(text);
                if (parts.Count == 2) break;
            }
            return parts.Count > 0 ? string.Join(" – ", parts) : $"#{index}";
        }

        // the fields one level under a list item
        private static IEnumerable<SerializedProperty> ItemFields(SerializedProperty item)
        {
            if (item.propertyType != SerializedPropertyType.Generic) yield break;
            var it = item.Copy();
            var end = item.GetEndProperty();
            if (!it.NextVisible(true)) yield break;
            int depth = item.depth + 1;
            do
            {
                if (SerializedProperty.EqualContents(it, end)) yield break;
                if (it.depth == depth) yield return it.Copy();
            } while (it.NextVisible(false));
        }

        // a field's value as text, for a match: a text, an object's name ("" for none), an enum's name, a number or a bool
        private static string FieldText(SerializedProperty p)
        {
            switch (p.propertyType)
            {
                case SerializedPropertyType.String: return p.stringValue;
                case SerializedPropertyType.ObjectReference: return p.objectReferenceValue != null ? p.objectReferenceValue.name : "";
                case SerializedPropertyType.Enum: return p.enumValueIndex >= 0 && p.enumValueIndex < p.enumNames.Length ? p.enumNames[p.enumValueIndex] : "";
                case SerializedPropertyType.Boolean: return p.boolValue ? "true" : "false";
                case SerializedPropertyType.Integer: return p.longValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
                // a float as it was typed (0.4, not the widened 0.4000000059604645)
                case SerializedPropertyType.Float:
                    return p.type == "float" ? p.floatValue.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                                             : p.doubleValue.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                default: return null;
            }
        }

        // * any text, ? one character, the rest as written
        private static System.Text.RegularExpressions.Regex Glob(string pattern)
            => new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(pattern.Trim()).Replace(@"\*", ".*").Replace(@"\?", ".") + "$");

        /// <summary>
        /// Whether a list item is chosen by a selector: alternatives between <c>|</c>, each a pattern on the item's id
        /// (<c>B0_*</c>) or terms joined by <c>&amp;</c>, a term <c>field=pattern</c> on one of its fields (a track's
        /// <c>nodeA=In 1a.*</c>: an object field is matched by the object's name, an enum by its name, a number as written).
        /// An alternative without <c>=</c> is one id pattern (an id may hold <c>&amp;</c>); a term whose field the items do
        /// not have is an id pattern too when they have ids (an id may hold <c>=</c>).
        /// </summary>
        private static bool ItemMatches(SerializedProperty item, string selector, string prefix)
        {
            string id = ItemIdOf(item);
            string NoId() => $"'{prefix}': its items have no id ({string.Join(", ", ItemIdFields)}): choose them by index, {prefix}[0], " +
                             $"or by a field, {prefix}[field=pattern] (fields: {string.Join(", ", ItemFields(item).Select(f => f.name))}).";
            foreach (string alternative in selector.Split('|'))
            {
                bool all = true;
                foreach (string term in alternative.Contains("=") ? alternative.Split('&') : new[] { alternative })
                {
                    int eq = term.IndexOf('=');
                    var p = eq < 0 ? null : item.FindPropertyRelative(term.Substring(0, eq).Trim());
                    string text = p != null ? FieldText(p) : null;
                    string pattern = text != null ? term.Substring(eq + 1) : term;
                    if (text == null && eq >= 0 && id == null)
                    {
                        string field = term.Substring(0, eq).Trim();
                        var fields = ItemFields(item).Where(f => FieldText(f) != null).Select(f => f.name).ToList();
                        throw new ArgumentException($"'{prefix}': its items have no field '{field}' to match." + NameSuggestions.DidYouMean(field, fields) +
                                                    $" Fields: {string.Join(", ", fields)}.");
                    }
                    text = text ?? id ?? throw new ArgumentException(NoId());
                    if (!Glob(pattern).IsMatch(text)) { all = false; break; }
                }
                if (all) return true;
            }
            return false;
        }

        /// <summary>
        /// The keys of a key whose list index is an item id, a pattern or a field match (a rack's 36 lanes were set one
        /// index at a time): <c>lanes[B0_*].node</c> = every lane whose id starts with <c>B0_</c>, <c>lanes[B0_S0_L0].node</c> =
        /// that lane, <c>lanes[*]</c> = every item; <c>*</c> any text, <c>?</c> one character, <c>|</c> between alternatives
        /// (<c>lanes[B0_*|B1_*]</c>), <c>field=pattern</c> on an item's field (<c>edges[nodeA=In 1a.*].capacity</c>), <c>&amp;</c>
        /// between terms that must all hold. An item's id is its <see cref="ItemIdFields"/> text. Returns (concrete key, item
        /// label) pairs.
        /// </summary>
        private static List<(string key, string id)> SelectedKeys(SerializedObject so, string key)
        {
            var m = Selector.Match(key);
            if (!m.Success) return new List<(string, string)> { (key, null) };
            string prefix = key.Substring(0, m.Index), rest = key.Substring(m.Index + m.Length), pattern = m.Groups[1].Value.Trim();
            string listPath = prefix.Contains("[") ? ItemPath(so, prefix) : prefix;
            var list = listPath != null ? so.FindProperty(listPath) : null;
            if (list == null || !list.isArray || list.propertyType == SerializedPropertyType.String) return null;
            var keys = new List<(string, string)>();
            var ids = new List<string>();
            for (int i = 0; i < list.arraySize; i++)
            {
                var item = list.GetArrayElementAtIndex(i);
                string id = ItemLabel(item, i);
                ids.Add(id);
                if (!ItemMatches(item, pattern, prefix)) continue;
                foreach (var (k, inner) in SelectedKeys(so, $"{prefix}[{i}]{rest}") ?? new List<(string, string)>())
                    keys.Add((k, inner ?? id));
            }
            if (keys.Count == 0) throw NoMatch(prefix, pattern, ids);
            return keys;
        }

        private static ArgumentException NoMatch(string prefix, string pattern, List<string> ids)
            => new ArgumentException($"No item of '{prefix}' matches '{pattern}' (its {ids.Count} items: {IdRange(ids)}; * = any text, ? = one character, " +
                                     "| between alternatives, field=pattern on a field, & between terms).");

        /// <summary>
        /// <c>simulean_set remove=true</c>: the items of a list chosen by the key's last index — a number
        /// (<c>edges[3]</c>), an id or pattern (<c>zones[Bridge*]</c>) or a field match (<c>edges[nodeA=In 1a.*|nodeB=In 1a.*]</c>)
        /// — taken out of it, one undo step. An outer list's item is chosen by its index (<c>zones[0].nodes[2]</c>). A selector
        /// that matches nothing, or an index past the end, is refused and nothing changes.
        /// </summary>
        private static object RemoveItemsOf(string element, string key, EditSession session = null)
        {
            var go = FindObject(element);
            key = (key ?? "").Trim();
            int open = key.LastIndexOf('[');
            if (open <= 0 || !key.EndsWith("]", StringComparison.Ordinal))
                throw new ArgumentException($"remove takes list items: '{key}' does not end in [index], [id or pattern] or [field=pattern] " +
                                            "(e.g. edges[3], edges[nodeA=In 1a.*|nodeB=In 1a.*]).");
            string prefix = key.Substring(0, open), selector = key.Substring(open + 1, key.Length - open - 2).Trim();
            if (Selector.IsMatch(prefix))
                throw new ArgumentException($"remove: choose the outer list's item by its index ('{prefix}'): only the last index may be an id, a pattern or a match.");
            if (selector.Length == 0) throw new ArgumentException($"remove: '{key}' names no item.");
            foreach (var c in go.GetComponents<MonoBehaviour>().OrderBy(c => IsSimuLean(c) ? 0 : 1))
            {
                if (c == null) continue;
                var so = new SerializedObject(c);
                string listPath = ItemPath(so, prefix, grow: false);
                var list = listPath != null ? so.FindProperty(listPath) : null;
                if (list == null || !list.isArray || list.propertyType == SerializedPropertyType.String) continue;
                // a rack's lanes are built from its layout: taken out here, its next rebuild would put them back
                if (c is UnityStorageRack && listPath == "lanes")
                    throw new ArgumentException($"'{go.name}'.lanes follow the rack's layout (bays, slotsPerBay, levels): change those, not the lanes.");
                var hit = new List<int>();
                if (System.Text.RegularExpressions.Regex.IsMatch(selector, @"^\d+$"))
                {
                    int index = int.Parse(selector, System.Globalization.CultureInfo.InvariantCulture);
                    if (index >= list.arraySize)
                        throw new ArgumentException($"'{go.name}'.{prefix} has {list.arraySize} items (indexes 0–{list.arraySize - 1}): no item {index} to remove.");
                    hit.Add(index);
                }
                else
                {
                    var labels = new List<string>();
                    for (int i = 0; i < list.arraySize; i++)
                    {
                        var item = list.GetArrayElementAtIndex(i);
                        labels.Add(ItemLabel(item, i));
                        if (ItemMatches(item, selector, prefix)) hit.Add(i);
                    }
                    if (hit.Count == 0) throw NoMatch(prefix, selector, labels);
                }
                var removed = hit.Select(i => ItemLabel(list.GetArrayElementAtIndex(i), i)).ToList();
                Undo.IncrementCurrentGroup();                       // its own undo step (a simulean_apply collapses its steps)
                Undo.SetCurrentGroupName($"Remove {go.name}.{prefix} items");
                Undo.RegisterCompleteObjectUndo(c, "Remove " + prefix + " items");
                foreach (int i in hit.OrderByDescending(i => i))
                {
                    var item = list.GetArrayElementAtIndex(i);
                    if (item.propertyType == SerializedPropertyType.ObjectReference) item.objectReferenceValue = null;
                    list.DeleteArrayElementAtIndex(i);
                }
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(c);
                EditorSceneManager.MarkSceneDirty(go.scene);
                var edit = new FieldEdit { Owner = go, Component = c, Key = prefix, Path = listPath, Session = session };
                RunPostSetHooks(edit, rebuild: true);
                RunPostSetHooks(edit, rebuild: false);
                const int Shown = 40;
                var items = removed.Take(Shown).ToList();
                if (removed.Count > Shown) items.Add($"… and {removed.Count - Shown} more");
                return new
                {
                    @object = go.name, component = c.GetType().Name, key, removed = removed.Count, items,
                    left = new SerializedObject(c).FindProperty(listPath).arraySize, rebuilt = edit.Rebuilt,
                    warnings = edit.Warnings.Where(w => w != null).ToList(),
                };
            }
            var known = Fields(SimuLeanComponent(go)).Select(f => f.path).ToList();
            throw new ArgumentException($"'{go.name}' has no list '{prefix}'" + (prefix.Contains("[") ? " (or an index in it is past the end of its list)." : ".") +
                                        NameSuggestions.DidYouMean(prefix, known));
        }

        /// <summary>A list of ids in short: all of them up to 6, else the first three, … the last, (count).</summary>
        internal static string IdRange(IList<string> ids)
            => ids.Count == 0 ? "none" : ids.Count <= 6 ? string.Join(", ", ids) : $"{ids[0]}, {ids[1]}, {ids[2]} … {ids[ids.Count - 1]} ({ids.Count})";

        // simulean_set on the items a selector chooses: each set as by its index, one answer
        private static object SetSelected(GameObject go, string key, string value, EditSession session)
        {
            List<(string key, string id)> keys = null;
            foreach (var c in go.GetComponents<MonoBehaviour>().OrderBy(c => IsSimuLean(c) ? 0 : 1))
            {
                if (c == null) continue;
                keys = SelectedKeys(new SerializedObject(c), key);
                if (keys != null) break;
            }
            if (keys == null)
            {
                string list = key.Substring(0, Selector.Match(key).Index);
                var known = Fields(SimuLeanComponent(go)).Select(f => f.path).ToList();
                throw new ArgumentException($"'{go.name}' has no list '{list}'." + NameSuggestions.DidYouMean(list, known));
            }
            var warnings = new List<string>();
            var alsoSet = new List<string>();
            var rebuilt = new List<string>();
            string last = null;
            foreach (var (k, _) in keys)
            {
                var one = SetField(go, k, value, session);
                last = one.value;
                foreach (string x in one.warnings) if (!warnings.Contains(x)) warnings.Add(x);
                if (one.alsoSet != null && !alsoSet.Contains(one.alsoSet)) alsoSet.Add(one.alsoSet);
                if (one.rebuilt != null) rebuilt.Add(one.rebuilt);
            }
            // one per item set: items without an id are named by their fields, and two of them may read alike
            var ids = keys.Select(x => x.id).ToList();
            return new { @object = go.name, key, value = last, matched = ids.Count, items = IdRange(ids),
                         alsoSet = alsoSet.Count > 0 ? string.Join("; ", alsoSet) : null,
                         rebuilt = rebuilt.Count > 0 ? rebuilt[rebuilt.Count - 1] : null, warnings };
        }

        /// <summary>
        /// The switch of a value set: setting <c>X</c> (or one of its keys) turns on the bool beside it that says
        /// whether <c>X</c> is used — <c>useX</c> (<c>usePieceTime</c>, <c>useChangeTime</c>, <c>useLeadTime</c>…),
        /// <c>overrideLoadTimes</c> for a use's <c>loadTime</c> / <c>unloadTime</c> (<c>overrideTimes</c> for a milk-run flow's), <c>overrideEmptiesTimes</c> for a milk run's
        /// <c>emptiesLoadTime</c> / <c>emptiesUnloadTime</c>. Returns the switch's path when it was off (null otherwise).
        /// </summary>
        internal static string SwitchOn(SerializedObject so, string path)
        {
            var parts = path.Split('.');
            for (int i = 0; i < parts.Length; i++)
            {
                string parent = i == 0 ? "" : string.Join(".", parts, 0, i) + ".";
                string name = parts[i];
                if (name.Length == 0 || name.Contains("[")) continue;
                var candidates = new List<string> { parent + "use" + char.ToUpperInvariant(name[0]) + name.Substring(1) };
                // a use's transportBy has overrideLoadTimes, a milk-run flow its own overrideTimes
                if (name == "loadTime" || name == "unloadTime") { candidates.Add(parent + "overrideLoadTimes"); candidates.Add(parent + "overrideTimes"); }
                if (name == "emptiesLoadTime" || name == "emptiesUnloadTime") candidates.Add(parent + "overrideEmptiesTimes");
                foreach (string s in candidates)
                {
                    var sw = so.FindProperty(s);
                    if (sw == null || sw.propertyType != SerializedPropertyType.Boolean || sw.boolValue) continue;
                    sw.boolValue = true;
                    return s;
                }
            }
            return null;
        }

        // a field of the rack's own (bays, slotsPerBay, levels, depth, pitches, style…), not the lanes it generates nor the
        // storage's shared settings: the layout the lanes are built from
        private static bool IsRackLayoutField(string path)
        {
            string top = path.Split('.', '[')[0];
            return typeof(UnityStorageRack).GetField(top, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
                                                         | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly) != null;
        }

        /// <summary>Rebuilds a rack's lanes and visuals as its inspector button does (one undo step with the edit).</summary>
        internal static string RebuildRack(UnityStorageRack rack)
        {
            Undo.RegisterFullObjectHierarchyUndo(rack.gameObject, "Rebuild Storage Locations");
            var filter = Debug.unityLogger.filterLogType;
            // its "Rebuilt storage layout" line: the answer says it; its warnings (e.g. a lane deeper than its style) still
            // reach the answer, naming the rack (the logger was switched off whole)
            Debug.unityLogger.filterLogType = LogType.Warning;
            try { rack.Rebuild(); }
            finally { Debug.unityLogger.filterLogType = filter; }
            EditorUtility.SetDirty(rack);
            EditorSceneManager.MarkSceneDirty(rack.gameObject.scene);
            // the extent it was built to (so pick faces are not placed inside the rack)
            var size = ModelLayout.SizeOf(rack.gameObject);
            // the lane ids, which are 0-based (not 1-based bays), and how to set one or a group
            var ids = rack.lanes.Where(l => l != null).Select(l => l.laneId).ToList();
            string lanes = ids.Count == 0 ? "" : $" Lanes {IdRange(ids)}, 0-based ({(rack.style == StorageRackStyle.FloorStorage ? "B<bay>_R<row>" : "B<bay>_S<slot>_L<level>")}): " +
                                                 $"set one with lanes[{ids[0]}].node, a group with lanes[{ids[0].Split('_')[0]}_*].node.";
            return rack.GetLayoutSummary() + (size != null ? $" Built extent {size[0].ToString("0.#", CultureInfo.InvariantCulture)} × {size[1].ToString("0.#", CultureInfo.InvariantCulture)} m (x × z)." : "") + lanes;
        }

        // 'properties.NAME' (the key a study varies): the element's user property (the SElementProperties component, added when missing), a
        // number or else a text; created when the element has none of that name (otherwise an agent has to add the component
        // and write its list through the generic tools, and a key goes in with its quotes)
        private static object SetProperty(GameObject go, string name, string value)
        {
            name = (name ?? "").Trim().Trim('"', '\'').Trim();
            if (name.Length == 0 || name.Contains("|")) throw new ArgumentException($"'properties.{name}': give a property name without '|' (e.g. properties.beds).");
            if (go.GetComponent<SElement>() == null) throw new ArgumentException($"'{go.name}' is not a model element: only elements have properties.");
            var props = go.GetComponent<SElementProperties>();
            bool added = props == null;
            if (added) props = Undo.AddComponent<SElementProperties>(go);
            var so = new SerializedObject(props);
            var list = so.FindProperty("properties");
            int index = -1;
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).FindPropertyRelative("key").stringValue == name) index = i;
            bool created = index < 0;
            if (created) { index = list.arraySize; list.arraySize++; }
            var pair = list.GetArrayElementAtIndex(index);
            pair.FindPropertyRelative("key").stringValue = name;
            string v = (value ?? "").Trim();
            bool number = double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d);
            pair.FindPropertyRelative("value").doubleValue = number ? d : 0;
            pair.FindPropertyRelative("text").stringValue = number ? "" : v;
            pair.FindPropertyRelative("reference").objectReferenceValue = null;
            if (!added) Undo.RegisterCompleteObjectUndo(props, "Set property " + name);   // one undo record per property, as SetOf
            so.ApplyModifiedProperties();      // registers the undo
            props.Rebuild();  // the lookup the component keeps (after a list change, as its inspector does)
            EditorSceneManager.MarkSceneDirty(go.scene);
            var warnings = new List<string>();
            if (!number) warnings.Add($"'{v}' is not a number: the property is a text (a study can vary only number properties).");
            return new { @object = go.name, component = nameof(SElementProperties), key = PropertyRecords.Key + "." + name,
                         value = number ? (object)d : v, created, componentAdded = added, warnings };
        }

        // Next Elements written by simulean_set get the checks of simulean_connect, as warnings
        private static IEnumerable<string> FlowWarnings(SElement a, string key)
        {
            if (!key.StartsWith("nextElements", StringComparison.Ordinal) || a.nextElements == null) yield break;
            if (!a.HasOutput) yield return $"'{a.name}' has no output: its Next Elements are not used.";
            foreach (var b in a.nextElements.Where(b => b != null && !TakesConnections(b)))
                yield return $"'{b.name}' takes no input: the connection from '{a.name}' is not used.";
            if (a.sendTo == SElement.SendMode.List)
                yield return $"'{a.name}' sends its items to a list: its Next Elements are not used (set sendTo to Elements).";
        }

        [CliCommand("simulean_add_team", "Place a resource team (operators, cranes, vehicles…) with n members. Pass its kind " +
                                         "(operator, agv, forklift, tugger, pallet truck, stacker crane, hall crane, robot…): the " +
                                         "members get that kind's 3D model and realistic speed (m/s), as the Library's team presets. " +
                                         "A kind is a preset over the team component's defaults: it sets only the members' 3D model, " +
                                         "speed = the kind's m/s and units = Physical (a robot also gets its arm cell); every other field " +
                                         "keeps the component default. " +
                                         "Without a kind, a team named after one (AGVs, Forklifts…) is of that kind; otherwise its members get the look of their travel (Network: an AGV, Axes: a crane, else an " +
                                         "operator) and the component default: speed 1 with units = Model (1 distance unit per model time " +
                                         "unit, not m/s). So kind=operator gives 1.2 m/s, no kind 1 distance unit per time unit. Assign it with simulean_set <station> processBy.team " +
                                         "<team> (or transportBy.team). The answer gives speed, units and speedFrom (the kind, the name or " +
                                         "the default). Undoable.", Tags = new[] { Tag })]
        public static object AddTeam(
            [CliArg("name", "Team name.", Required = true)] string name,
            [CliArg("members", "Number of members.")] int members = 1,
            [CliArg("travel", "Travel mode (TeamTravel: Straight — the default: straight lines between the elements —, Abstract — no travel —, Network, Grid, Matrix, Axes…); empty = the default.")] string travel = "",
            [CliArg("x", "World X (x, y, z all 0 = not given: the team goes in front of the model, not on an element).")] float x = 0, [CliArg("y", "World Y.")] float y = 0, [CliArg("z", "World Z.")] float z = 0,
            [CliArg("parent", "Parent GameObject (name or path); empty = its hierarchy group.")] string parent = "",
            [CliArg("kind", "Member kind: its 3D model and speed in m/s — operator, doctor, nurse, fitter, welder, painter, outfitter (1.2); bed / stretcher / wheelchair porter, pallet truck, agv, hall crane, level luffing crane (1.0); forklift (2.5); tugger, baggage train (a tractor and three carts), stacker crane (2.0); lorry, map lorry (22.2; the second drawn small, for the roads of a map); robot, vacuum robot, welding robot (1.5); goliath crane (0.6); spmt (0.8); welding gantry (0.5). Plurals and aliases accepted; setters, mechanics and other walking staff: operator. A kind sets the model, that speed and units = Physical (m/s), nothing else. Empty = the look of its travel and the component default: speed 1, units = Model (1 distance unit per model time unit).")] string kind = "")
            => AgentReply.Of(() => AddTeamOf(name, members, travel, x, y, z, parent, kind));

        private static object AddTeamOf(string name, int members, string travel, float x, float y, float z, string parent, string kind, bool given = false)
        {
            // checked before the scene changes; no kind: a team named after one ('AGVs', 'Forklifts') is of that kind
            var memberKind = LibraryPresets.KindOf(kind) ?? LibraryPresets.TryKindOf(name);
            bool kindByName = memberKind != null && LibraryPresets.KindOf(kind) == null;
            var entry = SimuLeanWindow.CollectEntries().FirstOrDefault(e => e.Type == typeof(UnityResourceTeam))
                        ?? throw new InvalidOperationException("No resource team in the Library.");
            // every argument checked before the scene changes (a bad travel left a placed team behind)
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A team needs a name.");
            EnsureFreeName(name);
            if (members < 1) throw new ArgumentException($"members: {members} — a team has at least 1 member.");
            TeamTravel? mode = null;
            if (!string.IsNullOrWhiteSpace(travel))
            {
                var names = Enum.GetNames(typeof(TeamTravel));
                string match = names.FirstOrDefault(n => string.Equals(n, travel.Trim(), StringComparison.OrdinalIgnoreCase))
                               ?? throw new ArgumentException($"travel: '{travel}' is not one of {string.Join(", ", names)}." + NameSuggestions.DidYouMean(travel, names));
                mode = (TeamTravel)Enum.Parse(typeof(TeamTravel), match);
            }
            Transform under = string.IsNullOrEmpty(parent) ? null : FindObject(parent).transform;
            // no position given: in front of the model, not at the origin on top of an element
            bool placed = !given && x == 0 && y == 0 && z == 0;
            if (placed) { var spot = ModelLayout.FreeSpotForTeam(); x = spot.x; z = spot.z; }
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            try
            {
                var go = SimuLeanWindow.Place(entry, new Vector3(x, y, z), under)
                         ?? throw new InvalidOperationException("The resource team could not be placed.");
                var team = go.GetComponent<UnityResourceTeam>();
                Undo.RegisterCompleteObjectUndo(go, "Add team " + name);
                Undo.RegisterCompleteObjectUndo(team, "Add team " + name);
                go.name = name;
                // the members are named after the team's final name (the first was 'Resource Team_1')
                team.members.Clear();
                team.AddMembers(members);
                if (mode.HasValue) team.travel = mode.Value;
                // the members' look: the kind asked (with its speed, as the team presets), else the travel's default — the
                // Library placed the default of Straight, before the travel was set (teams placed this way were drawn as boxes)
                if (memberKind != null) LibraryPresets.ApplyKind(team, memberKind);
                else LibraryPresets.ApplyLook(team, LibraryPresets.DefaultKind(team.travel));
                EditorUtility.SetDirty(team);
                EditorSceneManager.MarkSceneDirty(go.scene);
                var overlaps = ModelLayout.Overlaps(null, new[] { go.name }, go.scene);
                // where the speed came from, so the caller can tell which speed a team got
                string unitName = UnitySimClock.Instance != null ? SimuLean.Results.ResultMetrics.TimeUnitName(UnitySimClock.Instance.TimeUnitSeconds) : "model time unit";
                string speedFrom = memberKind == null
                    ? $"no kind: the team's default, {team.speed.ToString("0.###", CultureInfo.InvariantCulture)} distance unit per model time unit " +
                      $"(units Model: m per {unitName}); give a kind, or set speed and units = Physical for m/s"
                    : (kindByName ? $"the team's name: kind '{memberKind.Name}'" : $"kind '{memberKind.Name}'") +
                      $" — {memberKind.Speed.ToString("0.###", CultureInfo.InvariantCulture)} m/s (units Physical, converted by the clock's time unit)";
                return new { team = go.name, speedFrom, path = PathOf(go.transform), members = team.members.Select(m => m.name).ToList(), travel = team.travel.ToString(),
                             kind = (memberKind ?? LibraryPresets.DefaultKind(team.travel)).Name,
                             model = team.memberPrefab != null ? team.memberPrefab.name : null, speed = team.speed, units = team.units.ToString(),
                             at = new[] { (float)Math.Round(x, 1), (float)Math.Round(z, 1) },
                             placedAt = placed ? "no position given: in front of the model (move it with x / z, and to the origin itself with simulean_move x=0 z=0; or give the team a homeNode)" : null,
                             overlaps };
            }
            catch
            {
                TeamMemberPreviews.Revert(group);
                throw;
            }
            finally { Undo.CollapseUndoOperations(group); }
        }

        [CliCommand("simulean_load_table", "Give a Schedule Source its arrivals (columns Time, Name, Q, labels), a RateTable Source " +
                                           "its periods (columns Start, Rate, Name, labels: a table with Start and Rate and no Time " +
                                           "puts the source in RateTable mode), or a station with a setup its setup matrix (columns " +
                                           "from, to, time), from a table file (CSV, .data or Excel): a Data Table named after the " +
                                           "source / '<station> setup matrix' reads the file (created or reused) and is loaded; or a " +
                                           "Storage its stock at time 0 (columns lane, position, type, labels: one row per load; " +
                                           "Data Table '<storage> contents', checked against its lanes); or a Data Table of the scene the file its " +
                                           "expressions read (any columns); with " +
                                           "readAtRun the runs read the file as it is when they start.", Tags = new[] { Tag })]
        public static object LoadTable(
            [CliArg("object", "The Source, a station with a setup, a Storage or a Data Table (name or path).", Required = true)] string @object,
            [CliArg("file", "Table file: absolute, or relative to the project or to Assets/ — keep it in the model's folder (Assets/SimuLeanModels/<Model>/file.csv; a bare name is not looked up there). Read into the scene, not copied.", Required = true)] string file,
            [CliArg("sheet", "Excel sheet (empty = the first).")] string sheet = "",
            [CliArg("readAtRun", "Read the file at each run start (else the loaded copy).")] bool readAtRun = false)
            => AgentReply.Of(() => LoadTableOf(@object, file, sheet, readAtRun));

        private static object LoadTableOf(string source, string file, string sheet, bool readAtRun)
        {
            GameObject go;
            try { go = FindObject(source); }
            catch (ArgumentException e) when (e.Message.StartsWith("No object", StringComparison.Ordinal))
            {
                throw new ArgumentException(e.Message + " A data table of its own (read with table('Name', key, column)) is added first " +
                                            "(simulean_add_element type='Data Table'), then loaded by its name.");
            }
            var src = go.GetComponent<UnitySource>();
            var storage = src == null ? go.GetComponent<UnityStorageSystem>() : null;
            var station = src == null && storage == null ? go.GetComponent<ISetupUser>() as SElement : null;
            var data = src == null && station == null && storage == null ? go.GetComponent<UnityDataTable>() : null;
            if (src == null && station == null && storage == null && data == null)
                throw new ArgumentException($"'{source}' is neither a Source, a Storage, a Data Table nor a station with a setup (Multi-Server, Combiner, " +
                                            "Picking Station, Assembly Station, Stacker, Erection Dock).");
            // one undo group, reverted when the table cannot be loaded: nothing is left half done
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            try
            {
                return src != null ? LoadTableInto(src, file, sheet, readAtRun)
                     : storage != null ? LoadContentsInto(storage, file, sheet, readAtRun)
                     : data != null ? LoadDataInto(data, file, sheet, readAtRun)
                     : LoadMatrixInto(station, file, sheet, readAtRun);
            }
            catch
            {
                TeamMemberPreviews.Revert(group);
                throw;
            }
            finally { Undo.CollapseUndoOperations(group); }
        }

        // a data table the model's expressions read: any columns
        private static object LoadDataInto(UnityDataTable table, string file, string sheet, bool readAtRun)
        {
            ReadInto(table, file, sheet, readAtRun, "Load table " + table.name);
            EditorSceneManager.MarkSceneDirty(table.gameObject.scene);
            var columns = table.Rows.Keys.ToList();
            return new { table = table.TableName, rows = table.Rows.Values.First().Count, columns,
                         read = $"table('{table.TableName}', key, column): the key is looked up in '{columns[0]}', the first column" };
        }

        // a data table made to read a file, and read now; refused when there is no file or no rows
        internal static void ReadInto(UnityDataTable table, string file, string sheet, bool readAtRun, string undo)
        {
            Undo.RegisterCompleteObjectUndo(table, undo);
            table.source = SimuLean.Serialization.DataSourceKind.File;
            table.fileName = file;
            table.sheetName = sheet ?? "";
            table.readFileAtRun = readAtRun;
            if (table.ResolveFile() == null) throw new ArgumentException($"Table file '{file}' not found.");
            table.Load(ResultsOutput.DatabasePath(ResultsOutput.ProjectRoot));
            if (table.Rows.Count == 0) throw new InvalidOperationException($"'{file}' gave no table.");
            EditorUtility.SetDirty(table);
        }

        private static object LoadTableInto(UnitySource src, string file, string sheet, bool readAtRun)
        {
            Undo.RegisterCompleteObjectUndo(src, "Load table " + src.name);
            var table = src.dataTable;
            if (table == null)
            {
                var go = new GameObject(src.name + " table");
                Undo.RegisterCreatedObjectUndo(go, "Load table " + src.name);
                table = Undo.AddComponent<UnityDataTable>(go);
                table.tableName = src.name;
                if (ModelHierarchy.AutoOrganize) ModelHierarchy.Place(go);
                src.dataTable = table;
            }
            ReadInto(table, file, sheet, readAtRun, "Load table " + src.name);
            var rows = table.Rows;
            // a rate table: the columns Start and Rate without Time, or a source already in RateTable mode
            bool rates = src.mode == SourceMode.RateTable
                         || (rows.ContainsKey(SimuLean.Serialization.RateTables.StartColumn) && rows.ContainsKey(SimuLean.Serialization.RateTables.RateColumn) && !rows.ContainsKey("Time"));
            var rateNotes = new List<string>();
            if (rates && src.ratePeriods != null && src.ratePeriods.Count > 0)
            {
                rateNotes.Add($"The source's {src.ratePeriods.Count} inline rate period(s) were cleared: the table gives the periods now.");
                src.ratePeriods.Clear();
            }
            src.mode = rates ? SourceMode.RateTable : SourceMode.Schedule;
            EditorUtility.SetDirty(src);
            EditorSceneManager.MarkSceneDirty(src.gameObject.scene);
            if (rates) return RateTableRead(src, table, rows, rateNotes);
            // how the rows are read: Time, Name and Q by those exact column names, every other column a label
            int count = rows.Values.First().Count;
            var labels = rows.Keys.Where(k => k != "Time" && k != "Name" && k != "Q").ToList();
            var notes = new List<string>();
            foreach (string col in new[] { "Time", "Name", "Q" })
            {
                string near = rows.Keys.FirstOrDefault(k => k != col && string.Equals(k, col, StringComparison.OrdinalIgnoreCase));
                if (near != null) notes.Add($"Column '{near}' is read as a label, not as {col}: the column names Time, Name and Q are case-sensitive.");
            }
            if (!rows.ContainsKey("Time")) notes.Add("No column Time: every row arrives at once, at the start of the run.");
            string times = rows.TryGetValue("Time", out var t) && t.Count > 0 ? $"Time {t[0]} … {t[t.Count - 1]}" : "no Time column";
            // the arrivals as the source counts them: Q items per row (an integer; missing or not one = 1)
            int arrivals = 0;
            rows.TryGetValue("Q", out var qs);
            for (int i = 0; i < count; i++)
                arrivals += qs != null && i < qs.Count && int.TryParse(qs[i], System.Globalization.NumberStyles.Integer,
                                                                       System.Globalization.CultureInfo.InvariantCulture, out int q) ? Math.Max(0, q) : 1;
            if (qs != null && qs.Exists(v => !int.TryParse(v, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _)))
                notes.Add("Some Q cells are not whole numbers: those rows give 1 item.");
            string read = $"{count} rows, {arrivals} arrivals" +
                          (rows.ContainsKey("Q") ? " (Q items per row)" : " (one per row: no Q)") + $": {times}; " +
                          (rows.ContainsKey("Name") ? "Name = the item's name; " : "") +
                          (labels.Count > 0 ? "labels " + string.Join(", ", labels) : "no label columns");
            return new { source = src.name, table = table.TableName, rows = count, arrivals, columns = rows.Keys.ToList(), read, notes };
        }

        // a rate table's reading: one line per period, and what happens after the last one
        private static object RateTableRead(UnitySource src, UnityDataTable table, Dictionary<string, List<string>> rows, List<string> notes)
        {
            List<SimuLean.RatePeriod> periods;
            try { periods = SimuLean.Serialization.RateTables.PeriodsOf(rows, src.name); }
            catch (FormatException e) { throw new ArgumentException(e.Message); }
            var lines = new List<string>();
            for (int i = 0; i < periods.Count && i < 12; i++)
            {
                var p = periods[i];
                string end = i + 1 < periods.Count ? periods[i + 1].Start.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "end";
                lines.Add($"{p.Start.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} → {end}: rate " +
                          p.Rate.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) + " per time unit" +
                          (p.Rate == 0 ? " (none)" : "") + (p.ItemName != null ? $", items '{p.ItemName}'" : ""));
            }
            if (periods.Count > 12) lines.Add($"… {periods.Count - 12} more");
            var labels = rows.Keys.Where(k => k != "Start" && k != "Rate" && k != "Name").ToList();
            var last = periods[periods.Count - 1];
            notes.Add(last.Rate == 0
                ? $"After {last.Start.ToString(System.Globalization.CultureInfo.InvariantCulture)} the rate is 0: the source stops (a run that ends when empty ends at the last exit)."
                : $"The last rate ({last.Rate.ToString(System.Globalization.CultureInfo.InvariantCulture)}) holds to the end of the run: end with a period of rate 0 to close.");
            if (periods[0].Start > 0) notes.Add($"No arrivals before {periods[0].Start.ToString(System.Globalization.CultureInfo.InvariantCulture)} (the first period's start).");
            return new { source = src.name, mode = "RateTable", table = table.TableName, rows = periods.Count, columns = rows.Keys.ToList(),
                         read = lines, labels, notes };
        }

        // a station's setup matrix: a Data Table '<station> setup matrix' with the columns from, to, time
        private static object LoadMatrixInto(SElement station, string file, string sheet, bool readAtRun)
        {
            var setup = ((ISetupUser)station).Setup ?? throw new InvalidOperationException($"'{station.name}' has no setup.");
            Undo.RegisterCompleteObjectUndo(station, "Load setup matrix " + station.name);
            var table = setup.matrix;
            if (table == null)
            {
                var go = new GameObject(station.name + " setup matrix");
                Undo.RegisterCreatedObjectUndo(go, "Load setup matrix " + station.name);
                table = Undo.AddComponent<UnityDataTable>(go);
                table.tableName = station.name + " setup matrix";
                if (ModelHierarchy.AutoOrganize) ModelHierarchy.Place(go);
                setup.matrix = table;
            }
            Undo.RegisterCompleteObjectUndo(table, "Load setup matrix " + station.name);
            table.source = SimuLean.Serialization.DataSourceKind.File;
            table.fileName = file;
            table.sheetName = sheet ?? "";
            table.readFileAtRun = readAtRun;
            if (table.ResolveFile() == null) throw new ArgumentException($"Table file '{file}' not found.");
            table.Load(ResultsOutput.DatabasePath(ResultsOutput.ProjectRoot));
            var rows = table.Rows;
            if (rows.Count == 0) throw new InvalidOperationException($"'{file}' gave no table.");
            foreach (string col in new[] { "from", "to", "time" })
                if (!rows.ContainsKey(col))
                    throw new ArgumentException($"'{file}': a setup matrix needs the columns from, to, time (it has {string.Join(", ", rows.Keys)}).");
            EditorUtility.SetDirty(table);
            EditorUtility.SetDirty(station);
            EditorSceneManager.MarkSceneDirty(station.gameObject.scene);
            var warnings = new List<string>();
            if (setup.when == SetupWhen.None) warnings.Add($"'{station.name}' sets up never (setup.when = None): set setup.when to use the matrix.");
            // how the rows were read: one line each, the first setup and the wildcard named
            var read = SimuLean.SetupMatrix.Describe(rows["from"], rows["to"], rows["time"]);
            return new { station = station.name, table = table.TableName, rows = rows.Values.First().Count, columns = rows.Keys.ToList(),
                         label = setup.label, read, lookup = SimuLean.SetupMatrix.LookupText, notes = warnings };
        }

        // A storage's stock at time 0: the table read as its build reads it (lane, position, type, labels) and checked against
        // its lanes now, so a table that does not fit is refused here, naming the rows, not at the next run.
        private static object LoadContentsInto(UnityStorageSystem storage, string file, string sheet, bool readAtRun)
        {
            Undo.RegisterCompleteObjectUndo(storage, "Load contents " + storage.name);
            var table = storage.contentsFrom;
            if (table == null)
            {
                var go = new GameObject(storage.name + " contents");
                Undo.RegisterCreatedObjectUndo(go, "Load contents " + storage.name);
                table = Undo.AddComponent<UnityDataTable>(go);
                table.tableName = storage.name + " contents";
                if (ModelHierarchy.AutoOrganize) ModelHierarchy.Place(go);
                storage.contentsFrom = table;
            }
            Undo.RegisterCompleteObjectUndo(table, "Load contents " + storage.name);
            table.source = SimuLean.Serialization.DataSourceKind.File;
            table.fileName = file;
            table.sheetName = sheet ?? "";
            table.readFileAtRun = readAtRun;
            if (table.ResolveFile() == null) throw new ArgumentException($"Table file '{file}' not found.");
            table.Load(ResultsOutput.DatabasePath(ResultsOutput.ProjectRoot));
            var rows = table.Rows;
            if (rows.Count == 0) throw new InvalidOperationException($"'{file}' gave no table.");
            string laneColumn = Trimmed(storage.contentsLaneColumn, SimuLean.Storage.StorageContents.DefaultLaneColumn);
            string positionColumn = Trimmed(storage.contentsPositionColumn, SimuLean.Storage.StorageContents.DefaultPositionColumn);
            string typeColumn = Trimmed(storage.contentsTypeColumn, SimuLean.Storage.StorageContents.DefaultTypeColumn);
            string labelsColumn = Trimmed(storage.contentsLabelsColumn, SimuLean.Storage.StorageContents.DefaultLabelsColumn);
            List<SimuLean.Storage.InitialLoad> loads;
            try { loads = SimuLean.Serialization.StorageContentsTable.FromTable(SimuLean.Data.ModelTable.From(table.TableName, rows), laneColumn, positionColumn, typeColumn, labelsColumn); }
            catch (FormatException e) { throw new ArgumentException($"'{file}': {e.Message}"); }
            // its lanes as a run builds them (a probe storage on a clock of its own)
            var probe = new SimuLean.Storage.StorageSystem(storage.name, new SimClock(0))
            {
                PhysicalDimensions = storage.physicalDimensions,
                LengthLabel = storage.lengthLabel, WidthLabel = storage.widthLabel, HeightLabel = storage.heightLabel,
            };
            foreach (var lane in storage.ResolveLanes())
                probe.AddLane(new SimuLean.Storage.StorageLane(lane.LaneId, new SimuLean.Storage.Coordinate(lane.Position.x, lane.Position.y, lane.Position.z),
                                                               lane.Capacity, lane.Access, lane.Sku)
                              { SlotWidth = lane.SlotSize.x.AsTyped(), SlotHeight = lane.SlotSize.y.AsTyped(), SlotLength = lane.SlotSize.z.AsTyped() });
            var problems = SimuLean.Storage.StorageContents.Check(probe, loads);
            if (problems.Count > 0)
                throw new ArgumentException($"'{file}' does not fit storage '{storage.name}' ({problems.Count} problem(s)): " +
                                            string.Join("; ", problems.Take(10)) + (problems.Count > 10 ? $"; … {problems.Count - 10} more" : ""));
            EditorUtility.SetDirty(table);
            EditorUtility.SetDirty(storage);
            EditorSceneManager.MarkSceneDirty(storage.gameObject.scene);
            int places = probe.Lanes.Sum(l => l.Capacity);
            int lanesUsed = loads.Select(l => l.LaneId).Distinct().Count();
            var labels = rows.Keys.Where(k => k != laneColumn && k != positionColumn && k != typeColumn && k != labelsColumn).ToList();
            string read = $"{loads.Count} loads in {lanesUsed} of {probe.Lanes.Count} lanes ({places} places): " +
                          (rows.ContainsKey(positionColumn) ? $"stacked by '{positionColumn}' (1 = stored first)" : "stacked in row order") +
                          (rows.ContainsKey(typeColumn) ? $", type from '{typeColumn}'" : $", type '{SimuLean.Storage.StorageContents.DefaultType}'") +
                          "; " + (labels.Count > 0 ? "labels " + string.Join(", ", labels) : "no label columns") +
                          (rows.ContainsKey(labelsColumn) ? $"; label records from '{labelsColumn}'" : "");
            return new { storage = storage.name, table = table.TableName, rows = loads.Count, columns = rows.Keys.ToList(), read };
        }

        private static string Trimmed(string name, string fallback) => string.IsNullOrWhiteSpace(name) ? fallback : name.Trim();

        // ── reading and checking the whole model ────────────────

        [CliCommand("simulean_model", "The scene's model in one compact answer, as a run builds it: the clock (time unit, horizon, " +
                                      "warm-up, end condition, seed), every element (type, next elements in order, parameters under " +
                                      "the keys a study varies), the other connections, teams (members, labels, parameters), lists, " +
                                      "downtimes, reactions, data tables and the transport network (nodes with their positions and the " +
                                      "elements there, tracks with their lengths, the teams on it) — all by name; each team and downtime with its metrics " +
                                      "(the study metric path, the statistic names, a downtime's per-target paths downtime:Id@<target> " +
                                      "with a team target's members by name); info = the model card (what the " +
                                      "model represents, its KPIs, parameters worth varying, assumptions) when the scene has one. " +
                                      "section=logic answers instead every decision as one plain sentence (routing, admission, " +
                                      "release order, a team's request order and member choice, list queries and orders, waits, " +
                                      "reactions; a setting its strategy does not use is left out, a default is marked) with its raw " +
                                      "settings, what it reads and writes, and which property writes wake an admission; in Play also " +
                                      "its run-time counters (live: items per output and the last choice with the item's labels, " +
                                      "entries / refused checks of an admission, wake-ups, releases, requests served, a reaction's " +
                                      "fires, a rule's calls). section=layout answers instead where everything stands: a summary line " +
                                      "(counts, the model's extent, the floor) and the problems (overlapping footprints, gaps narrower " +
                                      "than an aisle, flow running against +X, a flow line crossing an element, objects off the floor or " +
                                      "outside the building, floating, decoration inside an element); the rows only when asked " +
                                      "(fields=, objects= or detail=full): one per object (type, at [x, z], rotY, footprint [length along " +
                                      "its own X, depth along its own Z, height], 3D model, stage along the flow; teams with members and " +
                                      "home; a storage's lanes), the transport nodes short, the decoration with detail=full or objects=. " +
                                      "section=view (in Play, also paused) answers what the run's views show now: a summary line (the " +
                                      "time, items held and drawn, teams) and the problems (items not drawn, outside their element, " +
                                      "floating, inside each other, piled above their station; members off their way or inside an " +
                                      "element; a load drawn away from its carrier, a train's coupled trailers counted as carried; a part " +
                                      "fitted to an item poking out of it); rows with objects= or detail=full (per element its " +
                                      "content, items drawn, how high they pile, its view's layout, each item's place, heading, look — model, " +
                                      "material, tint, variant —, carrier and fitted parts; per team each member's state, place, " +
                                      "way and load); section=layout is refused in Play (the views' own objects carry no mark). section=conveyors answers the conveyors (lanes drawn by their own bed, Transfers): a summary and the problems at their joints (every lane meeting the next one or its Transfer port end to end, within 1 cm and 2°), each with its fix (simulean_connect lays the missing Transfer or closes the joint); rows with objects= or detail=full. An answer over ~40 KB comes a page at a time: page says what it holds, " +
                                      "every section's parts and next, the offset of the rest. Read-only.", Tags = new[] { Tag })]
        public static object Model(
            [CliArg("object", "Only this element / team / list / downtime / reaction / table, or the transport network (network, its name; one of its nodes = that node, its tracks and who is there) (empty = the whole model).")] string @object = "",
            [CliArg("parameters", "Include the parameters (false = the structure only: smaller).")] bool parameters = true,
            [CliArg("root", "Model root GameObject (empty = the scene's model).")] string root = "",
            [CliArg("section", "What to answer: model (the default: structure and parameters), logic (the decisions: one sentence each with its settings, what it reads / writes, the admission wake-ups and notes) layout (where each object stands, its footprint and 3D model, and the layout's problems), view (in Play: what the run's views show now and their problems) or conveyors (each conveyor's ends, lengths and shape, and where conveyors meet badly: gaps, overlaps, offsets, height steps, a heading change or a side joint without a Transfer, a lane off its Transfer port, conveyors running through each other, a lane longer or shorter than drawn — each problem with the command that clears it).")] string section = "model",
            [CliArg("detail", "compact (default: empty texts and the scene's automatic points left out, a long or generated list such as a rack's lanes summarised per field) or full (every value; layout: every problem with its kind and severity, every node, the decoration, a storage's lanes).")] string detail = "compact",
            [CliArg("offset", "The first part of a page of an answer over ~40 KB (from 0; each element, team, list… is one part): the page's next gives it.")] int offset = 0,
            [CliArg("objects", "section=layout: only these objects 'A;B' (names or paths: their rows, decoration, nodes and the building's walls and columns too, network = every transport node; and the problems naming them); section=view: these elements / teams (their rows and problems); section=conveyors: these conveyors (their rows and problems).")] string objects = "",
            [CliArg("fields", "section=layout: the rows, with these fields 'at,footprint' (type, at, y, rotY, footprint, model, stage, members, home, lanes; all = every field; the name is always given). Without it, objects= or detail=full the answer is the summary and the problems.")] string fields = "",
            [CliArg("problems", "section=layout / view: only = the summary and every problem, never rows; none = no problems, the rows (every field unless fields=); empty = the problems (the first 30), and the rows when asked.")] string problems = "",
            [CliArg("aisle", "section=layout: the narrowest clear gap (m) between two elements the flow does not link that is not a problem (1 m: a person with a trolley; 3 for forklifts; 0 = no gap check).")] float aisle = 1f)
            => AgentReply.Of(() => WithOpenLayout(() =>
            {
                string only = string.IsNullOrWhiteSpace(@object) ? null : @object.Trim();
                string part = string.IsNullOrWhiteSpace(section) ? "model" : section.Trim().ToLowerInvariant();
                if (part != "model" && part != "logic" && part != "layout" && part != "view" && part != "conveyors")
                    throw new System.ArgumentException($"section: '{section}' is not a section (model, logic, layout, view or conveyors).");
                string level = string.IsNullOrWhiteSpace(detail) ? "compact" : detail.Trim().ToLowerInvariant();
                if (level != "compact" && level != "full")
                    throw new System.ArgumentException($"detail: '{detail}' is not compact or full.");
                var rootObject = string.IsNullOrEmpty(root) ? null : FindObject(root);
                // the network by its GameObject's name: the description names it 'network' (a model has one)
                if (only != null && UnityCompat.FindAll<UnityTransportNetwork>().Any(n => n != null && n.name == only))
                    only = SimuLean.Optimization.ModelDescription.NetworkKey;
                // the command that reads the next page: these same arguments
                string Quoted(string v) => v.Any(char.IsWhiteSpace) ? $"'{v}'" : v;
                string more = "simulean_model" + (string.IsNullOrWhiteSpace(@object) ? "" : " object=" + Quoted(@object.Trim()))
                              + (part != "model" ? " section=" + part : "") + (parameters || part == "layout" ? "" : " parameters=false")
                              + (level == "full" ? " detail=full" : "") + (string.IsNullOrEmpty(root) ? "" : " root=" + Quoted(root));
                if (part != "layout")
                {
                    // the layout's arguments mean nothing to the other sections: said, not ignored (the view takes objects and problems)
                    bool view = part == "view" || part == "conveyors";   // they take objects and problems too
                    string given = !view && !string.IsNullOrWhiteSpace(objects) ? "objects" : !string.IsNullOrWhiteSpace(fields) ? "fields"
                                 : !view && !string.IsNullOrWhiteSpace(problems) ? "problems" : aisle != LayoutCheck.DefaultAisle ? "aisle" : null;
                    if (given != null)
                        throw new System.ArgumentException($"{given}: only section=layout takes it (this is section={part})" +
                                                           (given == "objects" ? "; for one object of the model use object=." : "."));
                }
                if (part == "conveyors")
                {
                    // the conveyors as drawn in the scene and where they meet (read like the layout: as edited)
                    if (!parameters) throw new System.ArgumentException("parameters: section=conveyors has no parameters to leave out.");
                    string named = string.IsNullOrWhiteSpace(objects) ? only ?? "" : objects;
                    more += (string.IsNullOrWhiteSpace(objects) ? "" : " objects=" + Quoted(objects.Trim()))
                            + (string.IsNullOrWhiteSpace(problems) ? "" : " problems=" + problems.Trim());
                    return AnswerPages.Parts(ConveyorLayout.Answer(rootObject, named, problems, level == "full"), offset, more, MaxAnswer);
                }
                if (part == "view")
                {
                    // what the run's views show now: read from the scene in Play (the built model's items and their visuals) —
                    // the whole run, with its parameters: a root or the structure only mean nothing to it
                    if (!string.IsNullOrEmpty(root))
                        throw new System.ArgumentException("root: section=view reads the whole run in Play (name its elements or teams with objects=).");
                    if (!parameters) throw new System.ArgumentException("parameters: section=view has no parameters to leave out.");
                    var names = NameList(string.IsNullOrWhiteSpace(objects) ? only ?? "" : objects);
                    // the transport network: the teams travelling on it
                    if (names.Count == 1 && names[0] == SimuLean.Optimization.ModelDescription.NetworkKey)
                    {
                        names = ViewStateCheck.NetworkTeams();
                        if (names.Count == 0)
                            throw new System.ArgumentException("object: no team travels on the transport network; name the elements or teams to read (objects='A;B').");
                    }
                    more += (string.IsNullOrWhiteSpace(objects) ? "" : " objects=" + Quoted(objects.Trim()))
                            + (string.IsNullOrWhiteSpace(problems) ? "" : " problems=" + problems.Trim());
                    var answer = ViewStateCheck.Answer(ViewStateCheck.Of(), names.Count > 0 ? new HashSet<string>(names) : null, problems, level == "full");
                    return AnswerPages.Parts(answer, offset, more, MaxAnswer);
                }
                if (part == "layout")
                {
                    // the layout is read from the scene, not from the built model: a model that does not build still has one
                    string named = string.IsNullOrWhiteSpace(objects) ? only ?? "" : objects;
                    more += (string.IsNullOrWhiteSpace(objects) ? "" : " objects=" + Quoted(objects.Trim()))
                            + (string.IsNullOrWhiteSpace(fields) ? "" : " fields=" + Quoted(fields.Trim()))
                            + (string.IsNullOrWhiteSpace(problems) ? "" : " problems=" + problems.Trim())
                            + (aisle == LayoutCheck.DefaultAisle ? "" : " aisle=" + aisle.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    return AnswerPages.Parts(LayoutSection(rootObject, named, fields, problems, aisle, level == "full"), offset, more, MaxAnswer);
                }
                var model = SceneStudy.ModelOf(rootObject);
                if (part == "logic")
                {
                    var logic = SimuLean.Logic.ModelLogic.Of(model);
                    // in Play: the running model's run-time counters beside its decisions (read-only)
                    var running = Application.isPlaying ? UnityCompat.FindAny<UnitySimClock>()?.Model : null;
                    if (running != null) SimuLean.Logic.ModelLogic.Live(logic, running);
                    return AnswerPages.Parts(logic.ToData(only), offset, more, MaxAnswer);
                }
                var description = SimuLean.Optimization.ModelDescription.Of(model, parameters, only, full: level == "full");
                ModelLayout.AddFootprints(description, rootObject);   // where each element stands and its size on the floor
                var info = string.IsNullOrWhiteSpace(@object) ? CardInfo() : null;   // the model card (simulean_card)
                if (info == null) return AnswerPages.Parts(description, offset, more, MaxAnswer);
                var withInfo = new Dictionary<string, object> { ["info"] = info };
                foreach (var kv in description) withInfo[kv.Key] = kv.Value;
                return AnswerPages.Parts(withInfo, offset, more, MaxAnswer);
            }));

        [CliCommand("simulean_validate", "Check the scene's model without running it: extract it, build it (each scenario of the " +
                                         "optional study: factors / metrics as simulean_run_headless) and resolve the metrics. Answers ok " +
                                         "plus the errors and warnings a run would meet (extractor, build, study), with \"did you mean\"; a choice rule " +
                                         "without a Why, or used where the primitive it equals would do, is a warning; objects of the scene " +
                                         "whose prefab asset no longer exists or with a missing script are warned by name (and GUID); " +
                                         "the clock's levers and scenarios are checked and the model is built with each scenario.",
                     Tags = new[] { Tag })]
        public static object Validate(
            [CliArg("factors", "Catalog overrides 'path=v1|v2;…' or JSON to check too (as simulean_run_headless).")] string factors = "",
            [CliArg("metrics", "Named metrics 'name=path;…' or JSON to check too.")] string metrics = "",
            [CliArg("root", "Model root GameObject (empty = the scene's model).")] string root = "",
            [CliArg("scenarios", "Explicit scenarios instead of factors (JSON): [{\"name\": \"A\", \"Buf.capacity\": 2, \"replications\": 5}, ...] - every scenario gives every factor.")] string scenarios = "",
            [CliArg("where", "Keep only the combinations of the factors for which this holds, e.g. 'B1_capacity + B2_capacity <= 10' (a factor path with every character that is not a letter or digit as _).")] string where = "",
            [CliArg("derived", "Metrics computed per replication from the others and the study's factors (named as in where: B1.capacity -> B1_capacity), 'name=expression;...' (e.g. 'days=floor(span/24)', 'profit=10*out-100*B1_capacity'); reported as mean +- half-width like them.")] string derived = "",
            [CliArg("confidence", "Confidence level of the half-widths (0 = 0.95).")] double confidence = 0,
            [CliArg("warmup", "Warm-up time: statistics start after it (-1 = the model's).")] double warmup = -1,
            [CliArg("noProgress", "End condition: stop a run when no item has moved for this time while items wait (end reason NoProgress: a stall beside a periodic signal or reaction; 0 = off, -1 = the model's).")] double noProgress = -1,
            [CliArg("compareTo", "A scenario (its name, its 1-based position, or a layout's name when one scenario runs it) the others are compared with: each other scenario gets paired = per metric the mean difference to it over the runs of the same seed and its half-width (common random numbers: far tighter than comparing two means).")] string compareTo = "",
            [CliArg("experimenter", "Run a scene Experimenter's study (its factors, scenarios, metrics and settings); horizon, replications other than 1, seed other than 1 and the metrics given here override / are added.")] string experimenter = "",
            [CliArg("horizon", "Horizon the run would use, echoed in settings (-1 = the model's).")] double horizon = -1,
            [CliArg("replications", "Replications the run would use, echoed in settings (a scenario's own replications win).")] int replications = 1,
            [CliArg("seed", "First seed the run would use, echoed in settings.")] int seed = 1,
            [CliArg("design", DesignHelp)] string design = "",
            [CliArg("maxScenarios", MaxScenariosHelp)] int maxScenarios = 0,
            [CliArg("maxRuns", MaxRunsHelp)] int maxRuns = 0,
            [CliArg("layouts", LayoutsHelp)] string layouts = ""
            )
        {
            var answer = AgentReply.With(AgentReply.Of(() =>
            {
                var spec = Spec(horizon, replications, seed, factors, metrics, "", scenarios, where, derived, confidence, warmup, noProgress, compareTo, maxScenarios, maxRuns, design);
                if (OldModels.Refusal(string.IsNullOrEmpty(root) ? null : FindObject(root), EditorSceneManager.GetActiveScene(), out _) is string refusal)
                    return (object)new { errors = new List<string> { refusal }, warnings = new List<string>() };
                var laid = new SceneProblems();
                Action<SimuLean.Serialization.SimulationConfig> goOn = null;
                var study = MakeStudy(spec, root, experimenter, out var options, layouts, laid, goOn);
                var check = study.Check();
                var m = study.Model;
                // the experiment records (levers, scenarios) as the runtime interface reads them; each scenario built
                var experiment = SimuLean.Optimization.ExperimentCheck.Of(m);
                var experimentErrors = experiment.Errors.Concat(SimuLean.Optimization.ExperimentCheck.BuildProblems(m, experiment)).ToList();
                // what only the scene shows, of the scene as it stands, then what each layout adds to it
                var stands = SceneProblems.Of(string.IsNullOrEmpty(root) ? null : FindObject(root), m);
                // footprints that overlap on the floor: information, not an error (the run does not care; the picture does)
                var info = check.Info.Concat(ModelLayout.OverlapsByCause(stands.Overlaps)).Concat(stands.Info).Concat(laid.Info).ToList();
                return new
                {
                    // the run settings a run of this study would use (the time unit made visible:
                    // seconds and minutes are easy to confuse)
                    settings = StudySpec.Settings(study),
                    elements = m.Elements.Count, connections = m.Connections.Count, teams = m.ResourceTeams.Count,
                    // counted, never enumerated: a study past its limits is refused in errors with its count
                    scenarios = study.ScenarioCount, runs = study.RunCount, metrics = study.Metrics.Count,
                    errors = check.Errors.Concat(experimentErrors).Concat(stands.Errors).Concat(laid.Errors).ToList(),
                    warnings = check.Warnings.Concat(options.Warnings).Concat(experiment.Warnings).Concat(stands.Warnings).Concat(laid.Warnings).ToList(), info,
                };
            }), null, null);
            answer["ok"] = ((Newtonsoft.Json.Linq.JArray)answer["errors"]).Count == 0;
            return answer;
        }

        // ── running ──────────────────────────────────────────────────────────

        [CliCommand("simulean_run_headless", "Run the scene's model headless (the scene is not changed) and return per scenario " +
                                             "the end reasons counted, the named metrics (6 significant digits) and, when a run deadlocked or stalled, the " +
                                             "model block (makespan, deadlock and stall times…); with detail=full (the default without " +
                                             "metrics) every digit, the model block, the elements' (input, output, content, stay, " +
                                             "utilisation), resources', teams' and lists' KPIs and each run's end reason and " +
                                             "metric values (perRun). An answer over ~40 KB is a table of the first scenarios plus page: the " +
                                             "arguments (top, offset, sort) that read every scenario, a page at a time, with simulean_results action=read.", Tags = new[] { Tag })]
        public static object RunHeadless(
            [CliArg("horizon", "Horizon in model time units (-1 = the model's).")] double horizon = -1,
            [CliArg("replications", "Replications (seeds seed, seed+1, …).")] int replications = 1,
            [CliArg("seed", "First seed.")] int seed = 1,
            [CliArg("factors", "Catalog overrides 'path=value;…' (e.g. 'Buffer.capacity=4;team:Crew.members[skill=weld]=3'); " +
                               "a value list 'path=1|2|4' makes one scenario per level. Or JSON: {\"Buffer.capacity\": [2, 4], " +
                           "\"Src.tableSource\": \"sql: SELECT a; b\"} (values may then hold ; = |).")] string factors = "",
            [CliArg("metrics", "Named metrics 'name=path;…' (e.g. 'span=model.makespan;out=Sink.input'), or JSON " +
                               "{\"span\": \"model.makespan\", \"out\": \"Sink.input\"}.")] string metrics = "",
            [CliArg("root", "Model root GameObject (empty = the scene's model).")] string root = "",
            [CliArg("detail", "'metrics' = the named metrics per scenario to 6 significant digits, the model block when a run " +
                              "stalled (the default when metrics are given: small enough for an agent's context); 'full' = every digit, the " +
                              "model block, every element's and resource's KPIs (an element's tallies too, under their metric names) and " +
                              "perRun (each run's end reason and metric values).")] string detail = "",
            [CliArg("scenarios", "Explicit scenarios instead of factors (JSON): [{\"name\": \"A\", \"Buf.capacity\": 2, \"replications\": 5}, ...] - every scenario gives every factor.")] string scenarios = "",
            [CliArg("where", "Keep only the combinations of the factors for which this holds, e.g. 'B1_capacity + B2_capacity <= 10' (a factor path with every character that is not a letter or digit as _).")] string where = "",
            [CliArg("derived", "Metrics computed per replication from the others and the study's factors (named as in where: B1.capacity -> B1_capacity), 'name=expression;...' (e.g. 'days=floor(span/24)', 'profit=10*out-100*B1_capacity'); reported as mean +- half-width like them.")] string derived = "",
            [CliArg("confidence", "Confidence level of the half-widths (0 = 0.95).")] double confidence = 0,
            [CliArg("warmup", "Warm-up time: statistics start after it (-1 = the model's).")] double warmup = -1,
            [CliArg("file", TraceFileHelp)] string file = "",
            [CliArg("timeline", TimelineFileHelp)] string timeline = "",
            [CliArg("compare", CompareFileHelp)] string compare = "",
            [CliArg("noProgress", "End condition: stop a run when no item has moved for this time while items wait (end reason NoProgress: a stall beside a periodic signal or reaction; 0 = off, -1 = the model's).")] double noProgress = -1,
            [CliArg("compareTo", "A scenario (its name, its 1-based position, or a layout's name when one scenario runs it) the others are compared with: each other scenario gets paired = per metric the mean difference to it over the runs of the same seed and its half-width (common random numbers: far tighter than comparing two means).")] string compareTo = "",
            [CliArg("experimenter", "Run a scene Experimenter's study (its factors, scenarios, metrics and settings); horizon, replications other than 1, seed other than 1 and the metrics given here override / are added.")] string experimenter = "",
            [CliArg("top", "A page of the answer: how many scenarios it gives (0 = 25); an answer over ~40 KB gives a table of the first ones and the arguments of its pages.")] int top = 0,
            [CliArg("sort", "A page's order: a metric (ascending), -metric or 'metric desc' descending (empty = the plan's order; a large answer's table: the first metric).")] string sort = "",
            [CliArg("offset", "A page's first scenario, from 0 (the answer's page.next gives the next page).")] int offset = 0,
            [CliArg("design", DesignHelp)] string design = "",
            [CliArg("maxScenarios", MaxScenariosHelp)] int maxScenarios = 0,
            [CliArg("maxRuns", MaxRunsHelp)] int maxRuns = 0,
            [CliArg("layouts", LayoutsHelp)] string layouts = ""
            )
            => AgentReply.Of(() =>
            {
                var spec = Spec(horizon, replications, seed, factors, metrics, detail, scenarios, where, derived, confidence, warmup, noProgress, compareTo, maxScenarios, maxRuns, design);
                var files = RunFiles.Of(file, timeline, compare);
                Action<SimuLean.Serialization.SimulationConfig> goOn = null;
                var study = BuildStudy(spec, root, experimenter, out var options, out var warnings, layouts, goOn);
                study.RecordTimeline = files.Any;               // the state logs and the job recorder, read-only
                var settings = StudySpec.Settings(study);
                var executor = ExternalRunner.Prepare();
                var results = executor.Run(study);
                settings["ranIn"] = executor.Description;
                options.Finish(results);
                string projectRoot = ResultsOutput.ProjectRoot, scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
                var kept = Kept(results, projectRoot, scene);
                var last = LastStudyOf(kept, spec.Full, warnings, settings, study.Model, spec.CompareTo, files.Write(kept, projectRoot, scene));
                return AnswerPages.Study(last.Answer(spec.Full), top, sort, offset, PagesOf("last", spec.Full), MaxAnswer);
            });

        /// <summary>
        /// The last study the commands ran (<c>simulean_run_headless</c>, <c>simulean_run_start</c>) with what its answer is
        /// made of — its result set (<see cref="ResultsOutput.Last"/>), warnings, settings, model and reference scenario —, so
        /// that <c>simulean_results action=read resultSet=last</c> gives the same answer, a page at a time, without running
        /// it again. Written by the worker of a background run, read on the main thread: one reference, replaced whole.
        /// </summary>
        private sealed class StudyAnswerSource
        {
            public SimuLean.Results.ResultSet Set;
            public bool Full;
            public List<string> Warnings;
            public Dictionary<string, object> Settings;
            public SimuLean.Serialization.SimulationConfig Model;
            public string CompareTo;
            /// <summary>The files written for this study (arguments file and timeline), or null.</summary>
            public WrittenFiles Files;

            /// <summary>The study's answer; <paramref name="compareTo"/> (not empty) compares with another scenario than its own.</summary>
            public Dictionary<string, object> Answer(bool full, string compareTo = null)
                => WithFiles(StudySpec.Answer(Set, full, Warnings, Settings == null ? null : new Dictionary<string, object>(Settings), Model,
                                              string.IsNullOrWhiteSpace(compareTo) ? CompareTo : compareTo),
                             Files);
        }
        private static volatile StudyAnswerSource lastStudy;

        private static StudyAnswerSource LastStudyOf(SimuLean.Results.ResultSet set, bool full, List<string> warnings, Dictionary<string, object> settings,
                                                     SimuLean.Serialization.SimulationConfig model, string compareTo, WrittenFiles files = null)
        {
            var last = new StudyAnswerSource { Set = set, Full = full, Warnings = warnings.ToList(), Settings = settings, Model = model,
                                               CompareTo = compareTo, Files = files };
            lastStudy = last;
            return last;
        }

        /// <summary>The command that reads the pages of a result set's answer (<see cref="AnswerPages.Study"/>'s <c>more</c>).</summary>
        private static string PagesOf(string resultSet, bool full, string compareTo = null)
            => $"simulean_results action=read resultSet={resultSet}" + (full ? " detail=full" : "")
               + (string.IsNullOrWhiteSpace(compareTo) ? "" : " compareTo=" + (compareTo.Contains(" ") ? $"'{compareTo.Trim()}'" : compareTo.Trim()));

        /// <summary>The study of a command's arguments as data (the engine reads them, as the runner does).</summary>
        private static StudySpec Spec(double horizon, int replications, int seed, string factors, string metrics, string detail,
                                      string scenarios, string where, string derived, double confidence, double warmup, double noProgress,
                                      string compareTo = "", int maxScenarios = 0, int maxRuns = 0, string design = "")
        {
            // the limits: the command's, else the project's (the SimuLean window > Settings), else the engine's defaults
            var project = SimuLeanProjectSettings.Load();
            return new StudySpec
            {
                Horizon = horizon, Replications = replications, Seed = seed, Factors = factors ?? "", Metrics = metrics ?? "", Detail = detail ?? "",
                Scenarios = scenarios ?? "", Where = where ?? "", Derived = derived ?? "", Confidence = confidence, Warmup = warmup,
                NoProgress = noProgress, CompareTo = compareTo ?? "", Design = design ?? "",
                MaxScenarios = maxScenarios != 0 ? maxScenarios : project.maxStudyScenarios,
                MaxRuns = maxRuns != 0 ? maxRuns : project.maxStudyRuns,
            };
        }

        internal const string DesignHelp = "How the scenarios are picked from the factors: full (the default, every combination); " +
                                           "fractional[:III|IV|V] a two-level fractional factorial for screening (two levels per factor; " +
                                           "the smallest design of that resolution, IV by default); lhs:n a Latin hypercube of n scenarios " +
                                           "over each factor's range min|max (integers when both bounds are). The settings name the design.";

        internal const string LayoutsHelp = "Layouts of the scene to compare (simulean_layout), 'base; U-line; Two docks' or all: each is a level of the factor " +
                                            "layout, crossed with factors= (one that only some layouts have is n/a in the others), or named by the " +
                                            "scenarios= (\"layout\": \"U-line\"). Needs the scene saved; it is left as it was. Each layout takes some " +
                                            "seconds to make before the first run. Empty = the model as it stands.";

        internal const string MaxScenariosHelp = "Scenarios the study may have (0 = the project's limit, by default 10,000): a larger study is " +
                                                 "refused before anything is enumerated, with its count and what multiplies it. Raise it on purpose only.";
        internal const string MaxRunsHelp = "Runs (scenarios x replications) the study may have (0 = the project's limit, by default 100,000); " +
                                            "a search: its candidates x replications. Raise it on purpose only.";

        // ── the run's files: every item's stay in each element, every state interval ──

        private const string TraceFileHelp = "Also record every item's stay in each element (start, end) and write it to this " +
                                             "project-relative CSV (e.g. Temp/simulean_trace/run.csv; columns run, scenario, replication, " +
                                             "item, element, start, end): one run to the end gives, e.g., the whole progress curve. The " +
                                             "answer gives the file and the rows per scenario, never the rows. Empty = no trace.";
        private const string TimelineFileHelp = "Also record the state intervals of every element and resource (team member) and write " +
                                                "them to this project-relative CSV (e.g. Temp/simulean_trace/timeline.csv; columns run, " +
                                                "scenario, replication, scope (element | resource), name, state, start, end; one row per " +
                                                "stretch in one state, from the run's start or its warm-up to its end): when each station " +
                                                "worked, waited, was blocked or stopped and each member was busy, idle or off shift (the state " +
                                                "names: simulean_vocabulary section=states). The answer gives the file and the rows per " +
                                                "scenario, never the rows. Empty = no timeline.";

        private const string CompareFileHelp = "Compare each scenario's run with a recorded history: a project-relative CSV or Excel " +
                                               "file with columns item (the item's name in the job trace, or that name without its " +
                                               "number when items have names of their own), station (an element, or the common name of " +
                                               "parallel ones: Lathe = Lathe 1, Lathe 2), start, end (empty = not yet) and optional crew " +
                                               "(member names, ';') and weight (e.g. planned hours). The runs record their timeline; each " +
                                               "scenario gets comparison = start / end errors (avg, p90, max, bias; model - real), jobs " +
                                               "finished, same station, crew overlap, order (Kendall's tau per station) and progress, up to " +
                                               "the run's end (its first replication), and the per-job table goes to " +
                                               "Temp/simulean_trace/<history>_comparison.csv. See docs/agents/topics/history.md. Empty = no comparison.";


        /// <summary>A file a run wrote: its project-relative path and its rows per scenario.</summary>
        internal sealed class TraceInfo
        {
            public string File;
            public Dictionary<string, int> Rows;
            /// <summary><see cref="FileStamp"/> of the file it wrote over (null: there was none) and of the one it left.</summary>
            public string Before, Stamp;
        }

        /// <summary>The files a study wrote (each null when not asked).</summary>
        internal sealed class WrittenFiles
        {
            public TraceInfo Trace, Timeline, Comparison;
            /// <summary>Each scenario's comparison with the recorded history (<see cref="HistoryComparison.Summary"/>).</summary>
            public Dictionary<string, Dictionary<string, object>> Compared;
            /// <summary>A file that could not be written (the runs and their result set are kept all the same).</summary>
            public List<string> Errors = new List<string>();
        }

        /// <summary>The files a run command was asked for — <c>file</c> (the job trace) and <c>timeline</c> (the state
        /// intervals) —, checked before any run.</summary>
        internal readonly struct RunFiles
        {
            public readonly string Trace, Timeline, Compare;
            private RunFiles(string trace, string timeline, string compare) { Trace = trace; Timeline = timeline; Compare = compare; }
            /// <summary>Whether the runs must record their timeline (the state logs and the jobs).</summary>
            public bool Any => Trace != null || Timeline != null || Compare != null;

            public static RunFiles Of(string file, string timeline, string compare = "")
            {
                string t = ProjectFile(file, "file"), l = ProjectFile(timeline, "timeline"), c = ProjectFile(compare, "compare");
                if (t != null && l != null && string.Equals(t, l, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException($"file and timeline: both are '{t}' — give each its own file.");
                if (c != null && !System.IO.File.Exists(System.IO.Path.Combine(ResultsOutput.ProjectRoot, c)))
                    throw new ArgumentException($"compare: no file '{c}' in the project.");
                return new RunFiles(t, l, c);
            }

            /// <summary>Writes the files asked for from <paramref name="set"/> (null when none was).</summary>
            public WrittenFiles Write(ResultSet set, string projectRoot, string scene)
            {
                if (!Any) return null;
                var written = new WrittenFiles();
                // a file that cannot be written (open in another program, no room) must not lose the runs' answer
                TraceInfo Try(string kind, Func<TraceInfo> write)
                {
                    try { return write(); }
                    catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
                    { written.Errors.Add($"The {kind} file was not written: {ex.Message}"); return null; }
                }
                string trace = Trace, timeline = Timeline, compare = Compare;
                if (trace != null) written.Trace = Try("trace", () => WriteTrace(set, trace, projectRoot, scene));
                if (timeline != null) written.Timeline = Try("timeline", () => WriteTimeline(set, timeline, projectRoot, scene));
                if (compare != null) written.Comparison = Try("comparison", () => WriteComparison(set, compare, projectRoot, written));
                return written;
            }
        }

        /// <summary>A file argument as a project-relative path with / (null when empty); a rooted path or one that leaves
        /// the project is refused.</summary>
        private static string ProjectFile(string given, string argument)
        {
            if (string.IsNullOrWhiteSpace(given)) return null;
            string raw = given.Trim().Replace('\\', '/');
            // one spelling per file ("./Temp//a.csv" = "Temp/a.csv"), so two arguments naming one file are told apart
            string rel = string.Join("/", raw.Split('/').Where(p => p.Length > 0 && p != "."));
            if (System.IO.Path.IsPathRooted(raw) || raw.Split('/').Contains("..") || raw.EndsWith("/") || rel.Length == 0)
                throw new ArgumentException($"{argument}: '{given}' must be a file path inside the project (e.g. Temp/simulean_trace/run.csv).");
            return rel;
        }

        /// <summary>Writes every item's stay of <paramref name="set"/>'s runs (<see cref="ResultSet.JobsTable"/>) as CSV
        /// (empty <paramref name="traceFile"/> = Temp/simulean_trace/&lt;scene&gt;_&lt;time&gt;.csv).</summary>
        internal static TraceInfo WriteTrace(ResultSet set, string traceFile, string projectRoot, string scene)
            => WriteRunFile(set.JobsTable(), traceFile, "file", "", projectRoot, scene);

        /// <summary>Writes every state interval of <paramref name="set"/>'s runs (<see cref="ResultSet.TimelineTable"/>) as
        /// CSV (empty <paramref name="timelineFile"/> = Temp/simulean_trace/&lt;scene&gt;_&lt;time&gt;_timeline.csv).</summary>
        internal static TraceInfo WriteTimeline(ResultSet set, string timelineFile, string projectRoot, string scene)
            => WriteRunFile(set.TimelineTable(), timelineFile, "timeline", "_timeline", projectRoot, scene);

        private static TraceInfo WriteRunFile(SimuLean.Data.ResultTable table, string given, string argument, string suffix, string projectRoot, string scene)
        {
            string rel = ProjectFile(given, argument) ?? $"Temp/simulean_trace/{scene}_{DateTime.Now:yyyyMMdd_HHmmss_fff}{suffix}.csv";
            string path = System.IO.Path.Combine(projectRoot, rel);
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            string before = FileStamp(path);
            System.IO.File.WriteAllText(path, table.ToCsv(), new System.Text.UTF8Encoding(false));
            int scenario = table.Columns.ToList().IndexOf("scenario");
            return new TraceInfo
            {
                File = rel, Before = before, Stamp = FileStamp(path),
                Rows = table.Rows.GroupBy(r => Convert.ToString(r[scenario], CultureInfo.InvariantCulture)).ToDictionary(g => g.Key, g => g.Count()),
            };
        }

        /// <summary>Compares each scenario's first run with the recorded history in <paramref name="compare"/>
        /// (<see cref="HistoryComparison"/>): the summaries into <paramref name="written"/>, the per-job rows to
        /// Temp/simulean_trace/&lt;history&gt;_comparison.csv.</summary>
        internal static TraceInfo WriteComparison(ResultSet set, string compare, string projectRoot, WrittenFiles written)
        {
            var observed = HistoryComparison.Read(TableFiles.Read(System.IO.Path.Combine(projectRoot, compare)));
            var table = new SimuLean.Data.ResultTable("comparison", new[] { "scenario" }.Concat(HistoryJobColumns).ToArray());
            written.Compared = new Dictionary<string, Dictionary<string, object>>();
            foreach (var run in set.Runs.Where(r => r.Results != null && r.Error == null).GroupBy(r => r.Scenario).Select(g => g.OrderBy(r => r.Replication).First()))
            {
                var c = HistoryComparison.Compare(run.Results, observed);
                written.Compared[run.Scenario] = c.Summary.ToDictionary(kv => kv.Key,
                    kv => double.IsNaN(kv.Value) ? null : (object)Math.Round(kv.Value, 4));
                foreach (var row in c.JobsTable().Rows) table.Add(new object[] { run.Scenario }.Concat(row).ToArray());
            }
            string rel = $"Temp/simulean_trace/{System.IO.Path.GetFileNameWithoutExtension(compare)}_comparison.csv";
            string path = System.IO.Path.Combine(projectRoot, rel);
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllText(path, table.ToCsv(), new System.Text.UTF8Encoding(false));
            return new TraceInfo { File = rel, Rows = written.Compared.ToDictionary(kv => kv.Key, kv => observed.Count) };
        }

        private static readonly string[] HistoryJobColumns = new HistoryComparison().JobsTable().Columns.ToArray();

        /// <summary>Notes the run files a study wrote (trace, timeline, comparison) as written by these commands, so
        /// <c>simulean_results action=delete</c> can remove them. The answer may be built on a background job's thread:
        /// the paths wait in a queue that the delete (main thread) takes first.</summary>
        internal static void NoteWritten(WrittenFiles files)
        {
            if (files == null) return;
            foreach (var t in new[] { files.Trace, files.Timeline, files.Comparison })
                if (t?.File != null) RunFilesWritten.Enqueue(t);
        }

        internal static readonly System.Collections.Concurrent.ConcurrentQueue<TraceInfo> RunFilesWritten =
            new System.Collections.Concurrent.ConcurrentQueue<TraceInfo>();

        /// <summary>A study's answer with the files it wrote: <c>files</c> (their paths) and, on each scenario,
        /// <c>trace</c> / <c>timeline</c> = <c>{file, rows}</c> (its rows, never the rows themselves).</summary>
        internal static Dictionary<string, object> WithFiles(Dictionary<string, object> answer, WrittenFiles files)
        {
            if (files == null) return answer;
            NoteWritten(files);
            var paths = new Dictionary<string, object>();
            if (files.Trace != null) paths["trace"] = files.Trace.File;
            if (files.Timeline != null) paths["timeline"] = files.Timeline.File;
            if (files.Comparison != null) paths["comparison"] = files.Comparison.File;
            answer["files"] = paths;
            if (files.Errors.Count > 0)
                answer["warnings"] = (answer.TryGetValue("warnings", out object w) && w is IEnumerable<object> given ? given : Enumerable.Empty<object>())
                                     .Concat(files.Errors).ToList();
            if (answer.TryGetValue("scenarios", out object list) && list is IEnumerable<object> scenarios)
                foreach (var sc in scenarios)
                    if (sc is Dictionary<string, object> d && d.TryGetValue("scenario", out object name))
                    {
                        if (files.Trace != null) d["trace"] = Rows(files.Trace, (string)name);
                        if (files.Timeline != null) d["timeline"] = Rows(files.Timeline, (string)name);
                        if (files.Compared != null && files.Compared.TryGetValue((string)name, out var summary)) d["comparison"] = summary;
                    }
            return answer;

            Dictionary<string, object> Rows(TraceInfo t, string scenario)
                => new Dictionary<string, object> { ["file"] = t.File, ["rows"] = t.Rows.TryGetValue(scenario, out int n) ? n : 0 };
        }

        // ── long runs in the background ──────────────────────

        private sealed class BackgroundRun
        {
            public System.Threading.Tasks.Task<Dictionary<string, object>> Task;
            /// <summary>Whether the study answers in full (detail=full): its pages say so.</summary>
            public bool Full;
            public System.Threading.CancellationTokenSource Cancel;
            public int Done, Total;
            public DateTime Started;
            /// <summary>What is logged while the runs go on (worker threads included), for the completed answer.</summary>
            public AgentReply.LogCapture Log;
        }
        private static BackgroundRun background;

        /// <summary>Blocks until the background run of <c>simulean_run_start</c> has ended (its status is no longer
        /// running), at most <paramref name="seconds"/>; true when it ended (or there is none). Its work runs on worker
        /// threads, so blocking the main thread does not hold it up.</summary>
        internal static bool WaitForBackgroundRun(double seconds)
        {
            var run = background;
            if (run == null) return true;
            try { return run.Task.Wait(TimeSpan.FromSeconds(seconds)); }
            catch (AggregateException) { return true; }   // it failed: ended all the same (the status says how)
        }

        [CliCommand("simulean_run_start", "Start simulean_run_headless in the background (same arguments) and return at once: a long " +
                                          "study no longer blocks the editor or times the MCP out. Poll simulean_run_status; one run " +
                                          "at a time.", Tags = new[] { Tag })]
        public static object RunStart(
            [CliArg("horizon", "Horizon in model time units (-1 = the model's).")] double horizon = -1,
            [CliArg("replications", "Replications (seeds seed, seed+1, …).")] int replications = 1,
            [CliArg("seed", "First seed.")] int seed = 1,
            [CliArg("factors", "Catalog overrides 'path=v1|v2;…' or JSON, as simulean_run_headless.")] string factors = "",
            [CliArg("metrics", "Named metrics 'name=path;…' or JSON, as simulean_run_headless.")] string metrics = "",
            [CliArg("root", "Model root GameObject (empty = the scene's model).")] string root = "",
            [CliArg("detail", "'metrics' or 'full', as simulean_run_headless.")] string detail = "",
            [CliArg("scenarios", "Explicit scenarios instead of factors (JSON): [{\"name\": \"A\", \"Buf.capacity\": 2, \"replications\": 5}, ...] - every scenario gives every factor.")] string scenarios = "",
            [CliArg("where", "Keep only the combinations of the factors for which this holds, e.g. 'B1_capacity + B2_capacity <= 10' (a factor path with every character that is not a letter or digit as _).")] string where = "",
            [CliArg("derived", "Metrics computed per replication from the others and the study's factors (named as in where: B1.capacity -> B1_capacity), 'name=expression;...' (e.g. 'days=floor(span/24)', 'profit=10*out-100*B1_capacity'); reported as mean +- half-width like them.")] string derived = "",
            [CliArg("confidence", "Confidence level of the half-widths (0 = 0.95).")] double confidence = 0,
            [CliArg("warmup", "Warm-up time: statistics start after it (-1 = the model's).")] double warmup = -1,
            [CliArg("file", TraceFileHelp)] string file = "",
            [CliArg("timeline", TimelineFileHelp)] string timeline = "",
            [CliArg("compare", CompareFileHelp)] string compare = "",
            [CliArg("noProgress", "End condition: stop a run when no item has moved for this time while items wait (end reason NoProgress: a stall beside a periodic signal or reaction; 0 = off, -1 = the model's).")] double noProgress = -1,
            [CliArg("compareTo", "A scenario (its name, its 1-based position, or a layout's name when one scenario runs it) the others are compared with: each other scenario gets paired = per metric the mean difference to it over the runs of the same seed and its half-width (common random numbers: far tighter than comparing two means).")] string compareTo = "",
            [CliArg("experimenter", "Run a scene Experimenter's study (its factors, scenarios, metrics and settings); horizon, replications other than 1, seed other than 1 and the metrics given here override / are added.")] string experimenter = "",
            [CliArg("design", DesignHelp)] string design = "",
            [CliArg("maxScenarios", MaxScenariosHelp)] int maxScenarios = 0,
            [CliArg("maxRuns", MaxRunsHelp)] int maxRuns = 0,
            [CliArg("layouts", LayoutsHelp)] string layouts = ""
            )
            => AgentReply.Of(() =>
            {
                Action<SimuLean.Serialization.SimulationConfig> goOn = null;
                return RunStartOf(Spec(horizon, replications, seed, factors, metrics, detail, scenarios, where, derived, confidence, warmup, noProgress, compareTo, maxScenarios, maxRuns, design),
                                  root, experimenter, RunFiles.Of(file, timeline, compare), layouts, goOn);
            });

        private static object RunStartOf(StudySpec spec, string root, string experimenter, RunFiles files = default, string layouts = "",
                                         Action<SimuLean.Serialization.SimulationConfig> progress = null)
        {
            if (background != null && !background.Task.IsCompleted)
                throw new InvalidOperationException("A background run is going on: poll simulean_run_status (or cancel it there).");
            // the scene is read here, on the main thread; the runs go on a worker (the engine never touches Unity)
            var study = BuildStudy(spec, root, experimenter, out var options, out var warnings, layouts, progress);
            study.RecordTimeline = files.Any;
            bool full = spec.Full;
            string compareTo = spec.CompareTo;
            var settings = StudySpec.Settings(study);
            var startSettings = new Dictionary<string, object>(settings);
            var startWarnings = warnings.ToList();
            study.Threads = 0;                                   // all cores: the editor's main thread is free anyway
            var executor = ExternalRunner.Prepare();             // main thread: the runner outside the editor, or here
            var run = new BackgroundRun { Cancel = new System.Threading.CancellationTokenSource(), Started = DateTime.Now, Log = new AgentReply.LogCapture(job: true), Full = full,
                                          Total = (int)Math.Min(int.MaxValue, study.RunCount) };   // before the first run ends too
            string projectRoot = ResultsOutput.ProjectRoot, scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            // the run's scope flows into its worker (and the parallel runs it starts): its messages go to it alone
            using (run.Log.Enter(detached: true))
            run.Task = System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var results = executor.Run(study, run.Cancel.Token, (d, t) => { run.Done = d; run.Total = t; });
                    settings["ranIn"] = executor.Description;
                    options.Finish(results);
                    // the answer whole: simulean_run_status gives it, or a page of it
                    var kept = Kept(results, projectRoot, scene);
                    return LastStudyOf(kept, full, warnings, settings, study.Model, compareTo, files.Write(kept, projectRoot, scene)).Answer(full);
                }
                finally { run.Log.Dispose(); }
            });
            background = run;
            // copies: the worker writes settings["ranIn"] (and the answer reads warnings) while this answer is serialised on
            // the main thread — a short study ended during it ("Collection was modified", the intermittent
            // PipelineCommandsTests failure)
            return new { status = "running", runs = study.RunCount,
                         settings = new Dictionary<string, object>(startSettings), warnings = startWarnings };
        }

        [CliCommand("simulean_run_status", "The background run of simulean_run_start: 'running' (runs done / in all), then 'completed' " +
                                           "with the same answer as simulean_run_headless (over ~40 KB a table and its pages: top, offset, sort), or " +
                                           "'failed'. cancel=true stops it; wait=s answers as soon as the run ends (at most 55 s).", Tags = new[] { Tag })]
        public static System.Threading.Tasks.Task<object> RunStatus(
            [CliArg("cancel", "Stop the run (the runs done so far are kept).")] bool cancel = false,
            [CliArg("wait", "Seconds to wait for the job to end (0 = answer at once; at most 55): the answer comes as soon as it ends, so poll with wait instead of sleeping.")] double wait = 0,
            [CliArg("top", "A page of the answer: how many scenarios it gives (0 = 25); an answer over ~40 KB gives a table of the first ones and the arguments of its pages.")] int top = 0,
            [CliArg("sort", "A page's order: a metric (ascending), -metric or 'metric desc' descending (empty = the plan's order; a large answer's table: the first metric).")] string sort = "",
            [CliArg("offset", "A page's first scenario, from 0 (the answer's page.next gives the next page).")] int offset = 0)
        {
            if (cancel) AgentReply.Of(() => RunStatusOf(true, top, sort, offset));
            return JobWait.Until(() => AgentReply.Run(() => RunStatusOf(false, top, sort, offset)), wait);
        }

        private static object RunStatusOf(bool cancel, int top = 0, string sort = "", int offset = 0)
        {
            var run = background;
            if (run == null) return new { status = "none" };
            if (cancel && !run.Task.IsCompleted) run.Cancel.Cancel();
            if (!run.Task.IsCompleted)
                return new { status = "running", done = run.Done, total = run.Total, seconds = Math.Round((DateTime.Now - run.Started).TotalSeconds, 1) };
            if (run.Task.IsFaulted)
                return new { status = "failed", error = run.Task.Exception?.GetBaseException().Message,
                             errors = new[] { run.Task.Exception?.GetBaseException().Message }.Concat(run.Log.Errors).ToList(), warnings = run.Log.Warnings };
            var page = AnswerPages.Study(run.Task.Result, top, sort, offset, PagesOf("last", run.Full), MaxAnswer);
            return new { status = "completed", seconds = Math.Round((DateTime.Now - run.Started).TotalSeconds, 1),
                         result = AgentReply.With(page, run.Log.Errors, run.Log.Warnings) };
        }

        /// <summary>The study of <paramref name="spec"/> on the scene's model (or a scene Experimenter's), checked on the built
        /// model before any run (<see cref="Study.Check"/>): an error refuses the run (all its errors in the message);
        /// <paramref name="warnings"/> go into the answer.</summary>
        private static SimuLean.Optimization.Study BuildStudy(StudySpec spec, string root, string experimenter,
                                                              out StudyOptions options, out List<string> warnings, string layouts = "",
                                                              Action<SimuLean.Serialization.SimulationConfig> progress = null)
        {
            var study = MakeStudy(spec, root, experimenter, out options, layouts, null, progress);
            warnings = new List<string>(StudySpec.Checked(study));
            warnings.AddRange(options.Warnings);
            return study;
        }

        /// <summary>The study of <paramref name="spec"/> on the scene's model (extracted once), not checked. What the scene shows
        /// wrong in a layout and not in the base goes to <paramref name="laid"/>, or among the options' warnings.</summary>
        private static SimuLean.Optimization.Study MakeStudy(StudySpec spec, string root, string experimenter, out StudyOptions options, string layouts = "",
                                                             SceneProblems laid = null, Action<SimuLean.Serialization.SimulationConfig> progress = null, bool oneRun = false)
        {
            if (progress != null && (!string.IsNullOrWhiteSpace(layouts) || !string.IsNullOrWhiteSpace(experimenter)))
                throw new ArgumentException("progress: not with experimenter= or layouts=. Put a Work Progress in the scene: every run of it goes on from there.");
            SimuLean.Optimization.Study study;
            bool designed = !string.IsNullOrWhiteSpace(experimenter);
            var replayed = new List<string>();
            if (!string.IsNullOrWhiteSpace(layouts))
            {
                if (designed) throw new ArgumentException("layouts: not with experimenter= (its scenarios name the layouts they run; or give its factors here instead).");
                study = LayoutStudy(spec, root, layouts, replayed, laid);
            }
            else if (designed)
            {
                // a designed experiment saved in the scene runs in one call
                var component = FindObject(experimenter).GetComponent<SimuLean.Experimentation.Controller.Experimenter>()
                                ?? throw new ArgumentException($"'{experimenter}' has no Experimenter component.");
                var (found, models) = LayoutExperiments.ModelsFor(component, component.LayoutsRun, replayed, laid);
                study = found.PrepareStudy(models);
            }
            else study = SceneStudy.Of(string.IsNullOrEmpty(root) ? null : FindObject(root), progress, oneRun);
            options = spec.ApplyTo(study, designed);   // deterministic (one thread), and the editor stays responsive enough
            options.Warnings.AddRange(replayed);
            return study;
        }

        // a study of the MCP is published (the Results tab shows it) and never stored: agents' runs are working runs; the
        // user keeps one with Save in the Results tab
        private static SimuLean.Results.ResultSet Kept(SimuLean.Results.ResultSet set, string projectRoot, string scene)
        {
            set.Model = scene;
            ResultsOutput.Publish(set, projectRoot);
            return set;
        }

        [CliCommand("simulean_test", "Start the SimuLean EditMode tests (SimuLeanTestRunner; filter = part of a test name, empty = " +
                                     "all); poll simulean_test_status until 'completed' (or 'aborted': Unity's runner stopped mid-run, start again).", Tags = new[] { Tag, "tests" })]
        public static string Test([CliArg("filter", "Part of a test's full name (empty = all).")] string filter = "")
            => SimuLeanTestRunner.Start(filter ?? "");

        [CliCommand("simulean_test_status", "Status of the SimuLean EditMode tests started with simulean_test (JSON: status, passed, " +
                                            "failed, failures); wait=s answers as soon as the run ends (at most 55 s).", Tags = new[] { Tag, "tests" })]
        public static System.Threading.Tasks.Task<object> TestStatus([CliArg("wait", "Seconds to wait for the job to end (0 = answer at once; at most 55): the answer comes as soon as it ends, so poll with wait instead of sleeping.")] double wait = 0)
            => JobWait.Until(() => JobWait.Json(SimuLeanTestRunner.Status()), wait);

        // ── helpers ──────────────────────────────────────────────────────────

        private static SimuLeanWindow.Entry FindEntry(List<SimuLeanWindow.Entry> entries, string type)
            => TryFindEntry(entries, type)
               ?? throw new ArgumentException($"No Library entry '{type}'. Entries: {string.Join(", ", entries.Select(e => e.Name))}.");

        private static SimuLeanWindow.Entry TryFindEntry(List<SimuLeanWindow.Entry> entries, string type)
            => entries.FirstOrDefault(e => string.Equals(e.Name, type, StringComparison.OrdinalIgnoreCase))
               ?? entries.FirstOrDefault(e => e.Type != null && string.Equals(e.Type.Name, type, StringComparison.OrdinalIgnoreCase))
               ?? NormalisedEntry(entries, type);

        /// <summary>A name in any case, without spaces, hyphens or underscores ("MultiServer",
        /// which simulean_model prints, was refused): the entry whose Library name, component type, component type without
        /// its <c>Unity</c> prefix or engine type matches it, when one does (or several of one component: the plain element
        /// before its presets). Null when none or several differ.</summary>
        private static SimuLeanWindow.Entry NormalisedEntry(List<SimuLeanWindow.Entry> entries, string type)
        {
            string key = Normalised(type);
            if (key.Length == 0) return null;
            var registry = SimuLean.Serialization.ElementExtractorRegistry.CreateDefault();
            var matches = entries.Where(e => AliasesOf(e, registry).Contains(key)).ToList();
            if (matches.Count == 0) return null;
            if (matches.Select(e => (object)e.Type ?? e.Name).Distinct().Count() > 1) return null;
            return matches.FirstOrDefault(e => e.Type != null && Normalised(e.Name) == key)
                   ?? matches.FirstOrDefault(e => e.Type != null && !e.HasPrefab) ?? matches[0];
        }

        /// <summary>A wrapper type's name as the model names it, without the Unity prefix (UnityMultiServer → MultiServer).</summary>
        internal static string WithoutUnityPrefix(string typeName)
            => typeName.StartsWith("Unity", StringComparison.Ordinal) ? typeName.Substring(5) : typeName;

        private static HashSet<string> AliasesOf(SimuLeanWindow.Entry e, SimuLean.Serialization.ElementExtractorRegistry registry)
        {
            var set = new HashSet<string> { Normalised(e.Name) };
            if (e.Type != null)
            {
                set.Add(Normalised(e.Type.Name));
                set.Add(Normalised(WithoutUnityPrefix(e.Type.Name)));
                string engine = registry.EngineTypeOf(e.Type.Name);
                if (!string.IsNullOrEmpty(engine)) set.Add(Normalised(engine));
            }
            set.Remove("");
            return set;
        }

        private static string Normalised(string name)
            => new string((name ?? "").Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

        // The textbook names of other simulation tools (a server, a router, a conveyor) are not spelt like any Library
        // entry, so the did-you-mean found nothing for them: name the entry, or the mechanism, that plays that part.
        private static readonly (string[] words, string hint)[] GenericTypes =
        {
            (new[] { "server", "singleserver", "machine", "station", "workstation", "workcenter", "processor", "process" },
             " A server or machine is a Multi-Server: its 'capacity' is the number of parallel slots (1 = a single server)."),
            (new[] { "router", "splitter", "decide", "decision", "branch", "switch", "dispatcher" },
             " Routing is not an element: every element sends to its Next Elements by its 'outputStrategy' (Probability, " +
             "FirstAvailable, BestScore, Expression, a rule); a Queue in front of the branches is the usual router."),
            (new[] { "conveyor", "accumulatingconveyor", "belt", "transporter" },
             " A conveyor is a Length-Limited Lane (items accumulate by their length) or a Multi-Server / Delay with the transit time."),
            (new[] { "buffer", "store", "waitingline", "waitingroom" }, " A buffer is a Queue ('capacity' = its places)."),
            (new[] { "exit", "drain", "dispose" }, " Items leave the model at a Sink."),
            (new[] { "generator", "arrivals", "create" }, " Items enter the model at a Source."),
            (new[] { "assembly", "assemble", "join", "match" }, " Parts are joined by a Combiner (or an Assembly Station)."),
        };

        private static string GenericTypeHint(string normalised)
        {
            foreach (var (words, hint) in GenericTypes)
                if (words.Contains(normalised)) return hint;
            return null;
        }

        // the tools of the window's other tabs (Visualization, Analysis, Experiments…: labels, arrows, speed profile,
        // recorder, dashboard) — the scene views a model is shown with
        private static List<(Type type, SimuLeanToolAttribute info)> OtherTools(List<SimuLeanWindow.Entry> entries)
            => SimuLeanWindow.CollectTools().Where(t => entries.All(e => e.Type != t.type) && !t.info.OnMainCamera).ToList();

        private static (Type type, SimuLeanToolAttribute info) FindTool(string type, List<SimuLeanWindow.Entry> entries)
        {
            var tools = OtherTools(entries);
            var tool = tools.FirstOrDefault(t => string.Equals(t.info.DisplayName, type, StringComparison.OrdinalIgnoreCase)
                                                 || string.Equals(t.type.Name, type, StringComparison.OrdinalIgnoreCase));
            if (tool.type == null)
            {
                string key = Normalised(type);
                var near = tools.Where(t => Normalised(t.info.DisplayName) == key || Normalised(t.type.Name) == key).ToList();
                if (near.Count == 1) return near[0];
            }
            if (tool.type == null)
            {
                // a short did-you-mean (the error listed all ~150 entries); the names that share the most
                string key = Normalised(type);
                var registry = SimuLean.Serialization.ElementExtractorRegistry.CreateDefault();
                var ambiguous = key.Length == 0 ? new List<string>() : entries.Where(e => AliasesOf(e, registry).Contains(key)).Select(e => e.Name).Distinct().ToList();
                if (ambiguous.Count > 1)
                    throw new ArgumentException($"'{type}' names several Library entries: {string.Join(", ", ambiguous)} — give one of them.");
                var names = entries.Select(e => e.Name).Concat(tools.Select(t => t.info.DisplayName))
                                   .Concat(entries.Where(e => e.Type != null).Select(e => e.Type.Name)).Distinct().ToList();
                var contains = key.Length < 3 ? new List<string>() : names.Where(n => Normalised(n).Contains(key) || key.Contains(Normalised(n)) && Normalised(n).Length >= 4).Take(6).ToList();
                throw new ArgumentException($"No Library entry or tool '{type}'." + (GenericTypeHint(key) ?? NameSuggestions.DidYouMean(type, names) +
                                            (contains.Count > 0 ? $" Close: {string.Join(", ", contains)}." : "")) +
                                            " simulean_types (no type) lists them all.");
            }
            return tool;
        }

        private static GameObject PlaceTool((Type type, SimuLeanToolAttribute info) tool, Vector3 position, Transform under)
        {
            if (tool.info.Singleton && UnityCompat.FindAll(tool.type, true).OfType<Component>().FirstOrDefault(c => c.gameObject.scene.IsValid()) is Component existing)
                return existing.gameObject;
            var go = new GameObject(GameObjectUtility.GetUniqueNameForSibling(under, tool.info.DisplayName));
            Undo.RegisterCreatedObjectUndo(go, "Create " + tool.info.DisplayName);
            if (under != null) go.transform.SetParent(under, false);
            go.transform.position = position;
            Undo.AddComponent(go, tool.type);
            if (under == null) ModelHierarchy.Place(go);   // in its hierarchy group, as the Library places
            return go;
        }

        /// <summary>A scene object by hierarchy path ('/A/B' or 'A/B') or by name (unique among the loaded scenes).</summary>
        // an object the edited one holds: a relative path (Model/BodySocket) or a unique name at any depth (BodySocket) —
        // so a field can point at a part of the element's own model without the whole scene path
        private static GameObject InsideOwner(SerializedProperty p, string nameOrPath)
        {
            var owner = (p.serializedObject.targetObject as Component)?.transform;
            if (owner == null || string.IsNullOrEmpty(nameOrPath)) return null;
            var byPath = owner.Find(nameOrPath);
            if (byPath != null) return byPath.gameObject;
            if (nameOrPath.Contains("/")) return null;
            Transform found = null;
            foreach (var t in owner.GetComponentsInChildren<Transform>(true))
            {
                if (t == owner || t.name != nameOrPath) continue;
                if (found != null) return null;   // two of that name: the scene-wide lookup says which
                found = t;
            }
            return found != null ? found.gameObject : null;
        }

        internal static GameObject FindObject(string nameOrPath) => Find(nameOrPath, whole: false);

        /// <summary>As <see cref="FindObject"/>, for what is done to a group as one (moved, renamed, removed, repeated): of a preset's group
        /// and a part of the same name, the group; <see cref="FindObject"/> takes the part, since a group has nothing to set or connect.</summary>
        internal static GameObject FindWhole(string nameOrPath) => Find(nameOrPath, whole: true);

        private static GameObject Find(string nameOrPath, bool whole)
        {
            if (string.IsNullOrEmpty(nameOrPath)) throw new ArgumentException("No object named.");
            string path = nameOrPath.Trim().TrimStart('/');
            // in an apply: one object of that name is the answer; anything else is worked out in full, with its message
            if (SceneNameIndex.Active != null && !path.Contains('/') && SceneNameIndex.Active.Named(path) is List<Transform> one && one.Count == 1)
                return one[0].gameObject;
            var all = UnityCompat.FindAll<Transform>(true).Where(t => t != null && t.gameObject.scene.IsValid() && !EditorUtility.IsPersistent(t)).ToList();
            // Name#n: the n-th (1-based, in hierarchy order) of several objects of one name (decoration copies)
            int pick = 0;
            var hash = System.Text.RegularExpressions.Regex.Match(path, @"^(.*)#(\d+)$");
            if (hash.Success && !all.Any(t => t.name == path)) { path = hash.Groups[1].Value; pick = int.Parse(hash.Groups[2].Value); }
            var matches = path.Contains('/') ? all.Where(t => PathOf(t) == path).ToList() : all.Where(t => t.name == path).ToList();
            // an instance whose prefab is missing, by its plain name (Unity adds "(Missing Prefab with guid: …)")
            if (matches.Count == 0 && !path.Contains('/')) matches = all.Where(t => SceneIntegrity.BaseName(t.name) == path).ToList();
            if (pick > 0)
            {
                matches = matches.OrderBy(t => PathOf(t), StringComparer.Ordinal).ThenBy(t => t.GetSiblingIndex()).ToList();
                if (pick <= matches.Count) return matches[pick - 1].gameObject;
                throw new ArgumentException($"'{nameOrPath}': there are {matches.Count} objects named '{path}'.");
            }
            if (matches.Count > 1 && matches.FirstOrDefault(t => PresetGroups.IsGroup(t.gameObject) && matches.All(o => o.IsChildOf(t))) is Transform group && group != null)
            {
                if (whole) return group.gameObject;
                matches.Remove(group);
            }
            if (matches.Count == 1) return matches[0].gameObject;
            if (matches.Count == 0)
                throw new ArgumentException($"No object '{nameOrPath}' in the open scenes." + NameSuggestions.DidYouMean(path,
                    all.Where(t => (t.gameObject.hideFlags & HideFlags.DontSave) == 0 && t.GetComponents<MonoBehaviour>().Any(IsSimuLean)).Select(t => t.name)));
            throw new ArgumentException($"Several objects are named '{nameOrPath}': use the path ({string.Join(", ", matches.Select(PathOf).Distinct())})" +
                                        $" or '{path}#1' … '{path}#{matches.Count}' (in hierarchy order)" +
                                        (matches.Any(t => SceneIntegrity.IsMissingPrefab(t.gameObject))
                                            ? $"; those whose prefab is missing: simulean_remove object='{path}' missing=true." : "."));
        }

        // ── unique names ─────────────────────────────────────────

        /// <summary>The SimuLean objects (elements, teams, lists, tables, tools) of the open scenes named
        /// <paramref name="name"/>, other than <paramref name="except"/> (edit-time previews left out). Read from the scene, never from
        /// the <see cref="SceneNameIndex"/>: one operation may name several objects, each checked against the ones before.</summary>
        private static List<Transform> NamedLike(string name, GameObject except)
            => UnityCompat.FindAll<Transform>(true)
                .Where(t => t != null && t.gameObject != except && t.name == name && HoldsItsName(t) && t.GetComponents<MonoBehaviour>().Any(IsSimuLean))
                .ToList();

        // an object of the open scenes that is not a preview; the dressing is decoration: its names never block the model's
        private static bool HoldsItsName(Transform t)
            => t.gameObject.scene.IsValid() && !EditorUtility.IsPersistent(t) && (t.gameObject.hideFlags & HideFlags.DontSave) == 0 && !SceneDress.IsGenerated(t.gameObject);

        /// <summary>The names that the SimuLean objects of the open scenes and the groups placed by presets have, but for
        /// <paramref name="except"/>, each with one that has it.</summary>
        internal static Dictionary<string, GameObject> NamesTaken(HashSet<GameObject> except)
        {
            var taken = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            foreach (var t in UnityCompat.FindAll<Transform>(true))
                if (t != null && !except.Contains(t.gameObject) && (PresetGroups.IsGroup(t.gameObject) || t.GetComponents<MonoBehaviour>().Any(IsSimuLean)) && HoldsItsName(t))
                    taken[t.name] = t.gameObject;
            return taken;
        }

        private static bool IsTaken(string name, GameObject except) => NamedLike(name, except).Count > 0;

        /// <summary>
        /// Refuses a name another SimuLean object already has: studies, metrics and the commands find
        /// elements, teams and lists by name, so two with one name made a factor or a metric take the first silently.
        /// </summary>
        internal static void EnsureFreeName(string name, GameObject except = null)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("An empty name.");
            if (name.Contains('/')) throw new ArgumentException($"'{name}': a name cannot contain '/' (it separates a hierarchy path).");
            var taken = NamedLike(name, except);
            if (taken.Count > 0)
                throw new ArgumentException($"'{name}' is already the name of '{PathOf(taken[0])}' " +
                                            $"({taken[0].GetComponents<MonoBehaviour>().First(IsSimuLean).GetType().Name}): elements, teams " +
                                            $"and lists are found by name in studies and metrics, so each name is used once. Choose another, " +
                                            $"e.g. '{FreeName(name, except)}'.");
            // the group an object is in may share its name
            var group = UnityCompat.FindAll<PresetGroup>(true).FirstOrDefault(g => g.name == name && g.gameObject != except && HoldsItsName(g.transform)
                                                                                   && !(except != null && except.transform.IsChildOf(g.transform)));
            if (group != null)
                throw new ArgumentException($"'{name}' is already the name of the group '{PathOf(group.transform)}', placed by a preset: the commands move, rename and remove it " +
                                            $"by that name. Choose another, e.g. '{FreeName(name, except)}'.");
        }

        /// <summary>"Queue" → "Queue (2)", the first free.</summary>
        private static string FreeName(string name, GameObject except)
        {
            for (int k = 2; ; k++)
                if (!IsTaken($"{name} ({k})", except)) return $"{name} ({k})";
        }

        internal static string PathOf(Transform t) => t.parent == null ? t.name : PathOf(t.parent) + "/" + t.name;

        // a placeholder box is decoration (IsDecoration), not a model object: its name never blocks the model's
        /// <summary>A SimuLean component that makes its object part of the model or a tool; a decoration's own helpers (a
        /// placeholder box, a placed model's hidden parts) keep it decoration, and the mark of a preset's group keeps it a plain object.</summary>
        internal static bool IsSimuLean(Component c) => c != null && !(c is PlaceholderBox) && !(c is HiddenModelParts) && !(c is PresetGroup)
                                                        && (c.GetType().Namespace ?? "").StartsWith("SimuLean");

        internal static Component SimuLeanComponent(GameObject go)
            => (Component)go.GetComponent<SElement>() ?? go.GetComponents<MonoBehaviour>().FirstOrDefault(IsSimuLean)
               ?? (Component)go.GetComponent<HiddenModelParts>()   // a placed model's fields (simulean_params, a misspelt key)
               ?? throw new ArgumentException($"'{go.name}' has no SimuLean component.");

        /// <summary>A room as a room preset places it: a plain group with its floor zone and one element (its walls, its sign and the
        /// team that serves it with it) — one thing to who placed it, unlike an organiser group: one that holds the clock or a
        /// tool of the model (a list, a table, a walk grid) is none.</summary>
        internal static bool IsRoom(GameObject go)
            => go != null && !go.GetComponents<MonoBehaviour>().Any(IsSimuLean)
               && go.transform.Cast<Transform>().Any(t => t.GetComponent<UnityFloorZone>() != null)
               && go.GetComponentsInChildren<SElement>(true).Length == 1
               && !go.GetComponentsInChildren<MonoBehaviour>(true).Any(c => c is UnitySimClock || c is UnityTransportNode || IsModelTool(c));

        // a tool that is more than a view of the model, a room's own team aside
        internal static bool IsModelTool(MonoBehaviour c)
            => c != null && !(c is UnityResourceTeam)
               && Attribute.GetCustomAttribute(c.GetType(), typeof(SimuLeanToolAttribute)) is SimuLeanToolAttribute tool
               && tool.Category != SimuLeanToolCategories.Visualization;

        /// <summary>The elements and teams under a group: what the model names.</summary>
        internal static List<Component> PartsOf(GameObject go)
            => go.GetComponentsInChildren<SElement>(true).Cast<Component>().Concat(go.GetComponentsInChildren<UnityResourceTeam>(true)).ToList();

        // an object with no component of its own (a room, a template): the elements and teams to connect and set
        private static List<string> ContentsOf(GameObject go)
            => go.GetComponents<MonoBehaviour>().Any(IsSimuLean) ? null : PartsOf(go).Select(p => $"{p.name} ({p.GetType().Name})").ToList();

        private static object Describe(GameObject go, string placedAt = null)
        {
            var c = go.GetComponents<MonoBehaviour>().FirstOrDefault(IsSimuLean);
            var answer = Newtonsoft.Json.Linq.JObject.FromObject(new
                       { name = go.name, path = PathOf(go.transform), component = c != null ? c.GetType().Name : null,
                         position = new[] { go.transform.position.x, go.transform.position.y, go.transform.position.z },
                         size = ModelLayout.SizeOf(go),   // its footprint [x, z] in metres
                         contains = ContentsOf(go),
                         placedAt });                     // set when it was placed beside the model
            // a wall's place is its start, not its middle as an element's
            if (go.GetComponent<UnityModularWall>() is UnityModularWall wall) answer["runs"] = WallRun(wall);
            return answer;
        }

        private sealed class FieldInfo { public string path, type, value; }

        /// <summary>The visible serialized fields, nested ones by path (list elements left out).</summary>
        private static List<FieldInfo> Fields(Component c)
        {
            var list = new List<FieldInfo>();
            var so = new SerializedObject(c);
            var p = so.GetIterator();
            bool enter = true;
            while (p.NextVisible(enter))
            {
                enter = p.propertyType == SerializedPropertyType.Generic && !p.isArray && p.depth < 2;
                if (p.propertyPath == "m_Script" || p.propertyPath.Contains(".Array.")) continue;
                if (p.propertyType == SerializedPropertyType.Generic && !p.isArray) continue;   // its fields follow
                list.Add(new FieldInfo { path = p.propertyPath, type = TypeOf(p), value = ValueOf(p) });
            }
            return ActiveDistributionOnly(list);
        }

        // A distribution (RandomProcessConfig: strategyType + the fields of every type) shows only the fields of its active
        // type: 'delay.strategyType = Uniform' keeps delay.uniformMin / uniformMax, not the ~30 others.
        private static readonly Dictionary<string, string> DistributionPrefixes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Constant"] = "constant", ["Uniform"] = "uniform", ["Normal"] = "normal", ["Exponential"] = "exponential",
            ["Triangular"] = "triangular", ["Expression"] = "expression", ["Gamma"] = "gamma", ["Weibull"] = "weibull",
            ["LogNormal"] = "lognormal", ["Beta"] = "beta", ["ChiSquare"] = "chisquare", ["StudentT"] = "studentt",
            ["FDistribution"] = "fdist", ["Poisson"] = "poisson", ["Binomial"] = "binomial", ["DiscreteUniform"] = "discreteuniform",
            ["Discrete"] = "discrete",
        };

        // the distribution a field belongs to: the longest prefix it starts with (discreteUniformMin is DiscreteUniform's,
        // not Discrete's); null for a field of no distribution
        private static string OwnerPrefix(string leaf)
            => DistributionPrefixes.Values.Where(v => leaf.StartsWith(v, StringComparison.OrdinalIgnoreCase)).OrderByDescending(v => v.Length).FirstOrDefault();

        /// <summary>
        /// A field of a distribution that is not the active one (e.g. <c>delay.constantValue</c> while
        /// <c>delay.strategyType</c> is Uniform) changes nothing in a run — say so, naming the active type. Null otherwise.
        /// </summary>
        internal static string InactiveDistributionWarning(SerializedObject so, string key)
        {
            int dot = key.LastIndexOf('.');
            string parent = dot >= 0 ? key.Substring(0, dot + 1) : "", leaf = dot >= 0 ? key.Substring(dot + 1) : key;
            if (leaf == "strategyType") return null;
            var type = so.FindProperty(parent + "strategyType");
            if (type == null || type.propertyType != SerializedPropertyType.Enum || type.enumValueIndex < 0) return null;
            string active = type.enumNames[type.enumValueIndex];
            if (!DistributionPrefixes.TryGetValue(active, out string prefix)) return null;
            string owner = OwnerPrefix(leaf);
            if (owner == null || string.Equals(owner, prefix, StringComparison.OrdinalIgnoreCase)) return null;
            return $"'{key}' belongs to another distribution: the active one is {active}, so a run does not use it. " +
                   $"Set '{parent}strategyType' too.";
        }

        private static List<FieldInfo> ActiveDistributionOnly(List<FieldInfo> list)
        {
            var active = new Dictionary<string, string>();   // parent path → active field prefix
            foreach (var f in list)
            {
                if (!f.path.EndsWith("strategyType") || !f.type.StartsWith("enum(Constant|")) continue;
                string parent = f.path.Length > "strategyType".Length ? f.path.Substring(0, f.path.Length - "strategyType".Length) : "";
                if (DistributionPrefixes.TryGetValue(f.value ?? "", out string prefix)) active[parent] = prefix;
            }
            if (active.Count == 0) return list;
            return list.FindAll(f =>
            {
                int dot = f.path.LastIndexOf('.');
                string parent = dot >= 0 ? f.path.Substring(0, dot + 1) : "";
                string leaf = dot >= 0 ? f.path.Substring(dot + 1) : f.path;
                if (!active.TryGetValue(parent, out string prefix) || leaf == "strategyType") return true;
                string owner = OwnerPrefix(leaf);
                return owner == null || string.Equals(owner, prefix, StringComparison.OrdinalIgnoreCase);
            });
        }

        /// <summary>The element's config keys and values (what the catalog / a study varies); empty for a tool.</summary>
        /// <summary>The catalog keys under the <c>fields</c> paths (<c>fields=lanes</c> still answered ~130
        /// per-lane keys of the whole catalog): a key equal to a path or continuing it with <c>.</c> or <c>[</c>; no filter =
        /// every key.</summary>
        internal static Dictionary<string, string> CatalogUnder(Dictionary<string, string> catalog, string fields)
        {
            var prefixes = SplitList(fields).Select(x => x.Trim().TrimEnd('.')).Where(x => x.Length > 0).ToList();
            if (prefixes.Count == 0) return catalog;
            bool Under(string key) => prefixes.Any(p => key == p || key.StartsWith(p, StringComparison.Ordinal) && key.Length > p.Length
                                                                    && (key[p.Length] == '.' || key[p.Length] == '['));
            return catalog.Where(kv => Under(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        }

        /// <summary>The text settings of a catalog list (<see cref="ParameterInfo.IsText"/>): key → its kind and current text —
        /// the keys a study varies by texts (a priority expression, a request order written in place), never by a range.</summary>
        private static SortedDictionary<string, object> TextFactors(IEnumerable<ParameterInfo> catalog)
        {
            var d = new SortedDictionary<string, object>(StringComparer.Ordinal);
            foreach (var p in catalog) if (p.IsText) d[p.Key] = new Dictionary<string, object> { ["kind"] = "text", ["now"] = p.CurrentText };
            return d;
        }

        private static SortedDictionary<string, object> TextFactorsUnder(SortedDictionary<string, object> texts, string fields)
        {
            var keep = CatalogUnder(texts.Keys.ToDictionary(k => k, k => k), fields);
            return new SortedDictionary<string, object>(texts.Where(kv => keep.ContainsKey(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal);
        }

        /// <param name="texts">The text settings among its catalog keys (an element's, or a team's for a resource team).</param>
        /// <param name="structural">The keys of the result its schema declares structural (never a study factor).</param>
        private static Dictionary<string, string> CatalogOf(GameObject holder, Component c, out SortedDictionary<string, object> texts, out List<string> structural)
        {
            var result = new Dictionary<string, string>();
            texts = new SortedDictionary<string, object>(StringComparer.Ordinal);
            structural = new List<string>();
            if (c is UnityResourceTeam team)
            {
                var ofTeam = ModelParameterCatalog.ForTeam(UnityResourceTeamExtractor.Extract(team, team.TeamName));
                foreach (var p in ofTeam) result[p.Key] = p.CurrentText;
                texts = TextFactors(ofTeam);
                return result;
            }
            if (!(c is SElement element)) return result;
            var x = SceneExtractor.Extract(holder);
            if (!x.ElementIds.TryGetValue(element, out string id)) return result;
            var config = x.Config.Elements.Find(e => e.Id == id);
            if (config == null) return result;
            texts = TextFactors(ModelParameterCatalog.ForElement(config));
            // a value that is a team's, list's or element's internal id (Setter_576743:2304) is shown by its name
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var t in x.Config.ResourceTeams) if (!string.IsNullOrEmpty(t?.Id) && !string.IsNullOrEmpty(t.Name)) names[t.Id] = t.Name;
            foreach (var l in x.Config.Lists) if (!string.IsNullOrEmpty(l?.Id) && !string.IsNullOrEmpty(l.Name)) names[l.Id] = l.Name;
            foreach (var e in x.Config.Elements) if (!string.IsNullOrEmpty(e?.Id) && !string.IsNullOrEmpty(e.Name)) names[e.Id] = e.Name;
            foreach (var (path, value) in config.Values())
            {
                result[path] = value is string s && names.TryGetValue(s, out string name) ? name : Text(value);
                if (ModelParameterCatalog.IsStructural(config, path)) structural.Add(path);
            }
            structural.Sort(StringComparer.Ordinal);
            return result;
        }

        private static string Text(object v)
        {
            switch (v)
            {
                case null: return "";
                case string s: return s;
                case IFormattable f: return f.ToString(null, CultureInfo.InvariantCulture);
                case System.Collections.IDictionary d: return $"({d.Count} entries)";
                case System.Collections.IEnumerable e: return "[" + string.Join(", ", e.Cast<object>().Select(Text)) + "]";
                default: return v.ToString();
            }
        }

        private static string TypeOf(SerializedProperty p)
        {
            if (p.isArray && p.propertyType != SerializedPropertyType.String) return "list";
            switch (p.propertyType)
            {
                case SerializedPropertyType.Enum: return "enum(" + string.Join("|", p.enumNames) + ")";
                case SerializedPropertyType.ObjectReference: return "object(" + ObjectTypeName(p) + ")";
                default: return p.propertyType.ToString().ToLowerInvariant();
            }
        }

        private static string ObjectTypeName(SerializedProperty p)
        {
            string t = p.type;                                      // "PPtr<$UnityResourceTeam>"
            int a = t.IndexOf('$'), b = t.LastIndexOf('>');
            return a >= 0 && b > a ? t.Substring(a + 1, b - a - 1) : t;
        }

        private static string ValueOf(SerializedProperty p)
        {
            if (p == null) return null;
            if (IsDistribution(p)) return DistributionText(p);   // Triangular~3~4~6, not (RandomProcessConfig)
            if (p.isArray && p.propertyType != SerializedPropertyType.String)
            {
                var items = new List<string>();
                bool records = p.arraySize > 0 && p.GetArrayElementAtIndex(0).propertyType == SerializedPropertyType.Generic;
                int shown = Math.Min(p.arraySize, records ? 20 : 50);
                for (int i = 0; i < shown; i++)
                {
                    var item = p.GetArrayElementAtIndex(i);
                    // an empty object slot reads (none), not a blank between commas (inputOrder = [, ])
                    items.Add(item.propertyType == SerializedPropertyType.Generic ? ItemText(item, i)
                              : item.propertyType == SerializedPropertyType.ObjectReference && item.objectReferenceValue == null ? "(none)"
                              : ValueOf(item));
                }
                return "[" + string.Join(records ? "; " : ", ", items) + (p.arraySize > shown ? $"{(records ? ";" : ",")} … ({p.arraySize} items)" : "") + "]";
            }
            switch (p.propertyType)
            {
                case SerializedPropertyType.Integer: return p.longValue.ToString(CultureInfo.InvariantCulture);
                case SerializedPropertyType.Float: return p.doubleValue.ToString("R", CultureInfo.InvariantCulture);
                case SerializedPropertyType.Boolean: return p.boolValue ? "true" : "false";
                case SerializedPropertyType.String: return p.stringValue;
                case SerializedPropertyType.Enum: return p.enumValueIndex >= 0 && p.enumValueIndex < p.enumNames.Length ? p.enumNames[p.enumValueIndex] : p.intValue.ToString();
                case SerializedPropertyType.ObjectReference: return p.objectReferenceValue != null ? p.objectReferenceValue.name : "";
                case SerializedPropertyType.Vector3: return Invariant(p.vector3Value);
                case SerializedPropertyType.Vector2: return $"{p.vector2Value.x.ToString(CultureInfo.InvariantCulture)},{p.vector2Value.y.ToString(CultureInfo.InvariantCulture)}";
                case SerializedPropertyType.Color: return "#" + ColorUtility.ToHtmlStringRGBA(p.colorValue);
                default: return "(" + p.type + ")";
            }
        }

        /// <summary>
        /// A list item that is a record, readably (items printed as their type,
        /// <c>(RuleParameterValue)</c>): a rule parameter as <c>name = value</c>; a team member by its name (the generated one,
        /// <c>Operators_1</c>, when empty) and its properties; any other record as its set fields, <c>name</c> / <c>id</c>
        /// first, at most six, nested records and empty values left out (<c>simulean_params fields=…</c> or
        /// <c>detail=full</c> do not change this: the item's fields are listed under <c>listItems</c>).
        /// </summary>
        private static string ItemText(SerializedProperty item, int index)
        {
            if (item.type == nameof(RuleParameterValue))
                return $"{item.FindPropertyRelative("name")?.stringValue?.Trim()} = {item.FindPropertyRelative("value")?.stringValue}";
            if (item.type == nameof(ResourceMemberSpec))
            {
                string n = item.FindPropertyRelative("name")?.stringValue?.Trim();
                if (string.IsNullOrEmpty(n))
                    n = (item.serializedObject.targetObject is UnityResourceTeam t ? t.TeamName : "member") + "_" + (index + 1);
                var props = item.FindPropertyRelative("properties");
                string ps = props != null && props.arraySize > 0 ? ValueOf(props) : null;
                return ps != null ? $"{n} {ps}" : n;
            }
            string[] first = { "name", "id", "laneId", "sku", "kind" };
            // the item's values and a fresh item's: a field at its default is left out (an action lists what it sets)
            object current = null, fresh = null;
            try
            {
                current = item.boxedValue;
                if (current != null && current.GetType().GetConstructor(Type.EmptyTypes) != null) fresh = Activator.CreateInstance(current.GetType());
            }
            catch (Exception) { fresh = null; }
            bool AtDefault(string field)
            {
                if (fresh == null || Array.IndexOf(first, field) >= 0) return false;
                var f = current.GetType().GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (f == null) return false;
                object a = f.GetValue(current), b = f.GetValue(fresh);
                if (a is System.Collections.ICollection ca && b is System.Collections.ICollection cb) return ca.Count == 0 && cb.Count == 0;
                return Equals(a, b) || (a is Object ua && b is Object ub ? ua == ub : false);
            }
            var parts = new List<(string key, string value)>();
            var child = item.Copy();
            var end = item.GetEndProperty();
            bool enter = true;
            while (child.NextVisible(enter) && !SerializedProperty.EqualContents(child, end))
            {
                enter = false;
                if (child.depth != item.depth + 1 || AtDefault(child.name)) continue;
                string v;
                if (child.isArray && child.propertyType != SerializedPropertyType.String)
                    v = child.arraySize == 0 ? null
                      : child.GetArrayElementAtIndex(0).propertyType == SerializedPropertyType.Generic ? $"({child.arraySize} items)" : ValueOf(child);
                else if (child.propertyType == SerializedPropertyType.Generic) v = null;   // a nested group
                else v = ValueOf(child);
                if (string.IsNullOrEmpty(v) || v == "[]") continue;
                if (v.Length > 40) v = v.Substring(0, 37) + "…";
                parts.Add((child.name, v));
            }
            var ordered = parts.OrderBy(x => Array.IndexOf(first, x.key) is int k && k >= 0 ? k : first.Length).ToList();
            if (ordered.Count == 0) return "{}";
            return "{" + string.Join(", ", ordered.Take(6).Select(x => x.key + " = " + x.value)) + (ordered.Count > 6 ? ", …" : "") + "}";
        }

        private static string Invariant(Vector3 v)
            => $"{v.x.ToString(CultureInfo.InvariantCulture)},{v.y.ToString(CultureInfo.InvariantCulture)},{v.z.ToString(CultureInfo.InvariantCulture)}";

        // The numbers of a property (or inside it) outside what the inspector lets one enter are refused.
        private static void CheckLimits(GameObject go, Type type, SerializedProperty property)
        {
            var p = property.Copy();
            var end = property.GetEndProperty();
            do
            {
                if (p.propertyType != SerializedPropertyType.Float && p.propertyType != SerializedPropertyType.Integer) continue;
                var field = Editor.ExpressionField.FieldOf(type, p.propertyPath);
                if (field == null) continue;
                var range = (RangeAttribute)Attribute.GetCustomAttribute(field, typeof(RangeAttribute));
                double least = range?.min ?? ((MinAttribute)Attribute.GetCustomAttribute(field, typeof(MinAttribute)))?.min ?? double.NegativeInfinity, most = range?.max ?? double.PositiveInfinity;
                double v = p.propertyType == SerializedPropertyType.Float ? p.floatValue : p.longValue;
                if (v >= least && v <= most && !double.IsInfinity(v)) continue;
                string N(double x) => x.ToString("G6", CultureInfo.InvariantCulture);
                throw new ArgumentException($"'{go.name}'.{p.propertyPath} = {N(v)}: " + (range != null ? $"it goes from {N(least)} to {N(most)}." :
                                            double.IsInfinity(least) ? "it must be a number." : $"it must be {N(least)} or more."));
            }
            while (p.Next(p.propertyType == SerializedPropertyType.Generic) && !SerializedProperty.EqualContents(p, end));
        }

        private static void Assign(SerializedProperty p, string value)
        {
            value = value ?? "";
            if (IsDistribution(p)) { AssignDistribution(p, value); return; }   // 'Triangular~0.6~1~1.6'
            if (IsRuleParameterList(p)) { AssignRuleParameters(p, value); return; }   // 'FreeWeight = 0.5'
            if (p.propertyType == SerializedPropertyType.Generic && p.type == nameof(SimuLean.Collections.ListQuerySpec))
            { AssignQuery(p, value); return; }   // a pull query as one text: "sku == 'A'; qty > 0 | due desc"
            if (p.isArray && p.arrayElementType == nameof(ResourceMemberSpec) && int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int count))
            { ResizeMembers(p, count); return; }   // a team's size: 'members = 3'
            if (p.isArray && p.propertyType != SerializedPropertyType.String)
            {
                var parts = ListItems(p, value);
                // a list of plain texts written as a JSON array (["Roof","Glazing"]) keeps the texts, not their quotes; an
                // expression's quotes are its text literals and stay
                bool texts = p.arrayElementType == "string" && value.TrimStart().StartsWith("[", StringComparison.Ordinal)
                             && Editor.ExpressionField.AttributeOf(p.serializedObject.targetObject.GetType(), p.propertyPath) == null;
                p.arraySize = parts.Count;
                for (int i = 0; i < parts.Count; i++) Assign(p.GetArrayElementAtIndex(i), texts ? Unquoted(parts[i]) : parts[i]);
                return;
            }
            var inv = CultureInfo.InvariantCulture;
            switch (p.propertyType)
            {
                case SerializedPropertyType.Integer:
                    if (!long.TryParse(value.Trim(), NumberStyles.Integer, inv, out long l)) throw Bad(p, value, "a whole number", "4");
                    p.longValue = l;
                    break;
                case SerializedPropertyType.Float:
                    if (!double.TryParse(value.Trim(), NumberStyles.Float, inv, out double d)) throw Bad(p, value, "a number with '.' as the decimal point", "2.5");
                    p.doubleValue = d;
                    break;
                case SerializedPropertyType.Boolean:
                    if (!bool.TryParse(value.Trim(), out bool b)) throw Bad(p, value, "true or false", "true");
                    p.boolValue = b;
                    break;
                case SerializedPropertyType.String: p.stringValue = value; break;
                case SerializedPropertyType.Enum:
                    int index = Array.FindIndex(p.enumNames, n => string.Equals(n, value, StringComparison.OrdinalIgnoreCase));
                    if (index < 0 && !int.TryParse(value, out index))
                        throw new ArgumentException($"'{Friendly(p.propertyPath)}': '{value}' is not one of {string.Join(", ", p.enumNames)}." +
                                                    (ListModeHint(p.propertyPath, value) ?? NameSuggestions.DidYouMean(value, p.enumNames)));
                    p.enumValueIndex = index;
                    break;
                case SerializedPropertyType.ObjectReference:
                    p.objectReferenceValue = string.IsNullOrEmpty(value) || value == "null" ? null
                                           : IsAssetPath(value) ? AssetReferenceFor(p, value.Trim())
                                           : SceneOrLibrary(p, value.Trim());
                    break;
                case SerializedPropertyType.Vector3:
                    var v = Floats(p, value, 3, "x,y,z", "0,1.5,0");
                    p.vector3Value = new Vector3(v[0], v[1], v[2]);
                    break;
                case SerializedPropertyType.Vector2:
                    var v2 = Floats(p, value, 2, "x,y", "340,210");
                    p.vector2Value = new Vector2(v2[0], v2[1]);
                    break;
                case SerializedPropertyType.Color:
                    if (!ColorUtility.TryParseHtmlString(value, out Color col)) throw new ArgumentException($"'{Friendly(p.propertyPath)}': a colour is '#RRGGBB'.");
                    p.colorValue = col;
                    break;
                case SerializedPropertyType.ManagedReference:
                    p.managedReferenceValue = ManagedValue(p, value.Trim());
                    break;
                default:
                    throw new ArgumentException($"'{Friendly(p.propertyPath)}' ({p.type}) is not set by text: set its fields (e.g. '{Friendly(p.propertyPath)}.<field>').");
            }
        }

        // an object field: a scene object (one of the owner's own parts first), else — for a GameObject field — a library
        // model by its name (SkidConveyor/Skid, a carrier or a look), as simulean_place_model names them
        private static UnityEngine.Object SceneOrLibrary(SerializedProperty p, string value)
        {
            var inside = InsideOwner(p, value);
            if (inside != null) return ReferenceFor(p, inside);
            try { return ReferenceFor(p, FindObject(value)); }
            catch (ArgumentException)
            {
                var model = p.type == "PPtr<$GameObject>" ? LibraryModels.Load(value) : null;
                if (model != null) return model;
                string near = p.type == "PPtr<$GameObject>" ? LibraryModels.DidYouMean(value) : "";
                if (near.Length > 0) throw new ArgumentException($"'{Friendly(p.propertyPath)}': no object of the scene and no library model is named '{value}'." + near);
                throw;
            }
        }

        /// <summary>A team's member list set by a number: the first <paramref name="count"/> members are kept; a new one copies
        /// the last member's properties and load / unload times (not its spawn point) and continues its numbered name
        /// (<c>Operator 2</c> → <c>Operator 3</c>; else <c>&lt;Team&gt;_&lt;n&gt;</c>), so a study's <c>team:T.members</c> and the
        /// scene agree on who the members are.</summary>
        private static void ResizeMembers(SerializedProperty p, int count)
        {
            if (count < 1) throw new ArgumentException($"'{Friendly(p.propertyPath)}': {count} — a team has at least 1 member.");
            int before = p.arraySize;
            string last = before > 0 ? p.GetArrayElementAtIndex(before - 1).FindPropertyRelative("name").stringValue : "";
            var numbered = Regex.Match(last ?? "", @"^(.*?)(\d+)$");
            string team = (p.serializedObject.targetObject as UnityResourceTeam)?.TeamName ?? "Member";
            p.arraySize = count;   // Unity copies the last element into each new one
            for (int i = before; i < count; i++)
            {
                var m = p.GetArrayElementAtIndex(i);
                m.FindPropertyRelative("name").stringValue = numbered.Success
                    ? numbered.Groups[1].Value + (int.Parse(numbered.Groups[2].Value, CultureInfo.InvariantCulture) + i - before + 1)
                    : $"{team}_{i + 1}";
                m.FindPropertyRelative("spawnPoint").objectReferenceValue = null;
                if (before == 0) { m.FindPropertyRelative("properties").arraySize = 0; m.FindPropertyRelative("loadTime").floatValue = 0; m.FindPropertyRelative("unloadTime").floatValue = 0; }
            }
        }

        /// <summary>A list query (<c>pullQuery</c>) from its text: conditions <c>field op value</c> (or an expression) joined by
        /// <c>;</c>, then <c>|</c> and the order (<c>due desc</c>, <c>prio desc, age</c>); as the headless config writes it
        /// (<see cref="SimuLean.Collections.ListQuerySpec.Decode"/>).</summary>
        private static void AssignQuery(SerializedProperty p, string value)
        {
            SimuLean.Collections.ListQuerySpec spec;
            try { spec = SimuLean.Collections.ListQuerySpec.Decode((value ?? "").Trim()); }
            catch (FormatException e) { throw new ArgumentException($"'{Friendly(p.propertyPath)}': {e.Message} Example: sku == 'A'; qty > 0 | due desc."); }
            var conditions = p.FindPropertyRelative("conditions");
            conditions.arraySize = spec.conditions.Count;
            for (int i = 0; i < spec.conditions.Count; i++)
            {
                var c = conditions.GetArrayElementAtIndex(i);
                c.FindPropertyRelative("field").stringValue = spec.conditions[i].field;
                c.FindPropertyRelative("op").enumValueIndex = Array.IndexOf(Enum.GetValues(typeof(SimuLean.Collections.ListOp)), spec.conditions[i].op);
                c.FindPropertyRelative("value").stringValue = spec.conditions[i].value;
            }
            p.FindPropertyRelative("orderBy").stringValue = spec.orderBy ?? "";
            p.FindPropertyRelative("descending").boolValue = spec.descending;
        }

        /// <summary>
        /// The items of a list value: <c>[a, b]</c> or <c>a, b</c>, split only at the commas outside parentheses, brackets,
        /// braces and quotes (an exit label <c>pick(0.67, 'A', 0.33, 'B')</c> was cut into four broken items).
        /// One pair of brackets around the whole value is dropped; empty items are skipped; each item is trimmed.
        /// </summary>
        internal static List<string> SplitList(string value) => SplitItems(value).Where(x => x.Length > 0).ToList();

        // The items a list field gets. Its places mean something (a condition per chute, a weight per output), so an empty
        // item is never dropped: a text stays empty at its place, any other type refuses it — closing the list up moved the
        // later values to other places without a word. A comma after the last number or object is only a comma.
        private static List<string> ListItems(SerializedProperty p, string value)
        {
            var items = SplitItems(value);
            if (items.All(x => x.Length == 0) && items.Count == 1) return new List<string>();
            if (p.arrayElementType == "string") return items.Select(x => x == "\"\"" || x == "''" ? "" : x).ToList();
            while (items.Count > 0 && items[items.Count - 1].Length == 0) items.RemoveAt(items.Count - 1);
            int empty = items.IndexOf("");
            if (empty >= 0)
                throw new ArgumentException($"'{Friendly(p.propertyPath)}': item {empty + 1} of the list '{value}' is empty: give its value" +
                                            (p.arrayElementType.StartsWith("PPtr", StringComparison.Ordinal) ? " (null for none)." : "."));
            return items;
        }

        /// <summary>As <see cref="SplitList"/>, with the empty items at their places.</summary>
        private static List<string> SplitItems(string value)
        {
            string s = (value ?? "").Trim();
            if (s.Length >= 2 && s[0] == '[' && s[s.Length - 1] == ']' && ClosingOf(s, 0) == s.Length - 1)
                s = s.Substring(1, s.Length - 2);
            var parts = new List<string>();
            int depth = 0, start = 0;
            char quote = '\0';
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
                if (c == '\'' || c == '"') quote = c;
                else if (c == '(' || c == '[' || c == '{') depth++;
                else if ((c == ')' || c == ']' || c == '}') && depth > 0) depth--;
                else if (c == ',' && depth == 0) { parts.Add(s.Substring(start, i - start)); start = i + 1; }
            }
            parts.Add(s.Substring(start));
            return parts.Select(x => x.Trim()).ToList();
        }

        /// <summary>A list item without the one pair of quotes (<c>"…"</c> or <c>'…'</c>) round the whole of it; as it is
        /// otherwise.</summary>
        internal static string Unquoted(string item)
        {
            string s = (item ?? "").Trim();
            if (s.Length >= 2 && (s[0] == '"' || s[0] == '\'') && s[s.Length - 1] == s[0] && s.IndexOf(s[0], 1) == s.Length - 1)
                return s.Substring(1, s.Length - 2);
            return s;
        }

        // the index of the bracket that closes the one at 'open' (quotes respected), -1 when none
        private static int ClosingOf(string s, int open)
        {
            int depth = 0;
            char quote = '\0';
            for (int i = open; i < s.Length; i++)
            {
                char c = s[i];
                if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
                if (c == '\'' || c == '"') quote = c;
                else if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') { if (--depth == 0) return i; }
            }
            return -1;
        }

        /// <summary>
        /// A <c>[SerializeReference]</c> field set by type (the Optimizer's <c>algorithm</c>, which otherwise needs
        /// <c>eval</c>): a new instance of the concrete type named — its class name with or without its base type's
        /// suffix (<c>GeneticAlgorithm</c>, <c>RandomSearch</c>), or the start of it; <c>null</c> clears it. Its fields then
        /// take their defaults and are set by path (<c>algorithm.generations</c>).
        /// </summary>
        private static object ManagedValue(SerializedProperty p, string value)
        {
            if (value.Length == 0 || value == "null") return null;
            string[] declared = p.managedReferenceFieldTypename.Split(' ');   // "Assembly Namespace.Type"
            Type baseType = declared.Length == 2 ? Type.GetType(declared[1] + ", " + declared[0]) : null;
            if (baseType == null) throw new ArgumentException($"'{Friendly(p.propertyPath)}': its declared type '{p.managedReferenceFieldTypename}' is not found.");
            var types = TypeCache.GetTypesDerivedFrom(baseType).Append(baseType)
                                 .Where(t => !t.IsAbstract && !t.IsGenericType && t.GetConstructor(Type.EmptyTypes) != null).Distinct().ToList();
            string Short(Type t) => t.Name.EndsWith(baseType.Name) && t.Name.Length > baseType.Name.Length
                ? t.Name.Substring(0, t.Name.Length - baseType.Name.Length) : t.Name;
            string n = value.Replace(" ", "");
            var match = types.Where(t => string.Equals(t.Name, n, StringComparison.OrdinalIgnoreCase)
                                         || string.Equals(Short(t), n, StringComparison.OrdinalIgnoreCase)).ToList();
            if (match.Count == 0) match = types.Where(t => t.Name.StartsWith(n, StringComparison.OrdinalIgnoreCase)).ToList();
            if (match.Count != 1)
                throw new ArgumentException($"'{Friendly(p.propertyPath)}': '{value}' is {(match.Count == 0 ? "not" : "more than")} one of " +
                                            string.Join(", ", types.Select(Short)) + "." + NameSuggestions.DidYouMean(value, types.Select(Short)));
            return Activator.CreateInstance(match[0]);
        }

        /// <summary>A parse error that names the field, the value given, what was expected and an example (.NET's
        /// "Input string was not in a correct format" named none of them).</summary>
        private static ArgumentException Bad(SerializedProperty p, string value, string expected, string example)
            => new ArgumentException($"'{Friendly(p.propertyPath)}' ({TypeOf(p)}): '{value}' is not {expected} (e.g. '{example}').");

        private static float[] Floats(SerializedProperty p, string value, int n, string form, string example)
        {
            // '(x,y,z)' too, as a list of points is written: '[(0,0,0),(2,0,1)]'
            string s = value.Trim();
            if (s.Length >= 2 && s[0] == '(' && s[s.Length - 1] == ')') s = s.Substring(1, s.Length - 2);
            var parts = s.Split(',');
            var v = new float[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) throw Bad(p, value, $"'{form}' (numbers with '.')", example);
            if (v.Length != n) throw Bad(p, value, $"'{form}' ({n} numbers)", example);
            return v;
        }

        /// <summary>The object of <paramref name="go"/> an object field takes (the GameObject, its transform or a component of
        /// the field's type).</summary>
        private static Object ReferenceFor(SerializedProperty p, GameObject go)
        {
            string type = ObjectTypeName(p);
            if (type == "GameObject") return go;
            if (type == "Transform") return go.transform;
            var c = go.GetComponents<Component>().FirstOrDefault(x => x != null && TypeChain(x.GetType()).Any(t => t.Name == type));
            return c != null ? c : throw new ArgumentException($"'{go.name}' has no {type} for '{Friendly(p.propertyPath)}'.");
        }

        // a two-way travel-path track between two nodes, in the network that holds them (else the scene's)
        private static object ConnectNodes(UnityTransportNode a, UnityTransportNode b, bool oneWay)
        {
            var net = a.GetComponentInParent<UnityTransportNetwork>() ?? b.GetComponentInParent<UnityTransportNetwork>()
                      ?? UnityCompat.FindAny<UnityTransportNetwork>()
                      ?? throw new ArgumentException("No Transport Network in the scene: place one (simulean_add_element 'Transport Network') and the nodes under it.");
            Undo.RegisterCompleteObjectUndo(net, "Connect " + a.name);
            var warnings = new List<string>();
            // two one-way tracks may run between the same nodes, one each way
            var track = net.edges.FirstOrDefault(e => e.nodeA == a && e.nodeB == b)
                        ?? net.edges.FirstOrDefault(e => e.nodeA == b && e.nodeB == a && (e.bidirectional || !oneWay));
            if (track == null) net.edges.Add(track = new UnityTransportNetwork.EdgeDefinition { nodeA = a, nodeB = b, bidirectional = !oneWay });
            else if (track.bidirectional == oneWay)
                warnings.Add($"The track {track.nodeA.name} – {track.nodeB.name} is there already, {(track.bidirectional ? "both ways" : "one way")}: nothing changed " +
                             "(simulean_set edges[…].bidirectional, or simulean_disconnect first).");
            EditorUtility.SetDirty(net);
            EditorSceneManager.MarkSceneDirty(net.gameObject.scene);
            return new
            {
                network = net.name, track = track.nodeA.name + (track.bidirectional ? " <-> " : " -> ") + track.nodeB.name,
                length = Vector3.Distance(a.transform.position, b.transform.position), warnings,
            };
        }

        private static bool IsAssetPath(string value)
        {
            string v = value.Trim();
            return (v.StartsWith("Assets/", StringComparison.Ordinal) || v.StartsWith("Packages/", StringComparison.Ordinal))
                   && System.IO.Path.HasExtension(v);
        }

        // an asset for an object field (a member prefab, an output strategy asset…): the asset itself, or the prefab's
        // component of the field's type
        private static Object AssetReferenceFor(SerializedProperty p, string path)
        {
            string type = ObjectTypeName(p);
            var assets = AssetDatabase.LoadAllAssetsAtPath(path);
            if (assets == null || assets.Length == 0) throw new ArgumentException($"No asset '{path}'.");
            var main = AssetDatabase.LoadMainAssetAtPath(path);
            if (main is GameObject prefab && type != "GameObject")
                return type == "Transform" ? prefab.transform : ReferenceFor(p, prefab);
            var match = new[] { main }.Concat(assets).FirstOrDefault(a => a != null && TypeChain(a.GetType()).Any(t => t.Name == type));
            return match != null ? match : throw new ArgumentException($"'{path}' is not a {type} for '{Friendly(p.propertyPath)}'.");
        }

        private static IEnumerable<Type> TypeChain(Type t)
        {
            for (; t != null; t = t.BaseType) yield return t;
        }

        private static double? Finite(double v) => double.IsNaN(v) || double.IsInfinity(v) ? (double?)null : v;
    }
}
