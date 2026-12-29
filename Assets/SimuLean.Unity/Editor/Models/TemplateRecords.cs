using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The edit templates kept with a model (<c>simulean_apply</c>, an <c>each</c> with <c>save</c>): <c>Templates/</c>
    /// beside its card, one <c>.json</c> each and a copy of its tables. A record of how part of the model was made, never
    /// read by a run nor applied again by itself: the scene is what counts.
    /// </summary>
    public static class TemplateRecords
    {
        public const string Folder = "Templates";

        /// <summary>The model folder the open scene's templates are kept in; throws when the scene is not a model with a card.</summary>
        internal static string FolderOf(string scenePath)
        {
            var card = SimuLeanModels.CardOf(scenePath);
            if (card == null)
                throw new ArgumentException($"save: the open scene ({(string.IsNullOrEmpty(scenePath) ? "untitled" : scenePath)}) is not a model with a card, " +
                                            "which keeps the template: make the model first (simulean_models action=new) or leave \"save\" out.");
            return FolderBeside(AssetDatabase.GetAssetPath(card));
        }

        private static string FolderBeside(string cardPath) => Path.GetDirectoryName(cardPath).Replace('\\', '/') + "/" + Folder;

        /// <summary>Writes the record; true when it replaced one of the same name.</summary>
        internal static bool Write(string folder, string name, JObject written, IReadOnlyDictionary<string, string> tables, JObject made)
        {
            string full = Path.Combine(ResultsOutput.ProjectRoot, folder);
            Directory.CreateDirectory(full);
            var template = (JObject)written.DeepClone();
            template.Remove("save");
            var record = new JObject { ["name"] = name };
            foreach (var p in made.Properties()) record[p.Name] = p.Value;
            var paths = new List<string>();
            // every table it reads: the outer one under the template's name, the others under it and their own
            var copies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var holder in EditTemplates.TableHolders(template))
            {
                string table = Path.GetFullPath(tables[(string)holder["rows"]]);
                if (!copies.TryGetValue(table, out string copy))
                {
                    string ext = Path.GetExtension(table).ToLowerInvariant(), own = Path.GetFileNameWithoutExtension(table);
                    string stem = holder == template ? name : own.StartsWith(name + "_", StringComparison.OrdinalIgnoreCase) ? own : name + "_" + own;
                    copy = stem + ext;
                    for (int k = 2; copies.Values.Contains(copy, StringComparer.OrdinalIgnoreCase); k++) copy = $"{stem}_{k}{ext}";
                    copies[table] = copy;
                }
                holder["rows"] = Folder + "/" + copy;
            }
            // read before any is written: a table may be the copy an earlier record left here
            var contents = copies.ToDictionary(c => c.Value, c => File.ReadAllBytes(c.Key));
            foreach (var c in contents)
            {
                File.WriteAllBytes(Path.Combine(full, c.Key), c.Value);
                paths.Add(folder + "/" + c.Key);
            }
            record["template"] = template;
            string file = Path.Combine(full, name + ".json");
            bool replaced = File.Exists(file);
            File.WriteAllText(file, record.ToString(Newtonsoft.Json.Formatting.Indented) + "\n");
            paths.Add(folder + "/" + name + ".json");
            foreach (string p in paths) AssetDatabase.ImportAsset(p);
            return replaced;
        }

        /// <summary>The templates kept beside <paramref name="card"/>, by name: what each made and when.</summary>
        public static List<Dictionary<string, object>> Of(SimuLeanModelCard card)
        {
            var list = new List<Dictionary<string, object>>();
            string path = card != null ? AssetDatabase.GetAssetPath(card) : "";
            if (string.IsNullOrEmpty(path)) return list;
            string folder = FolderBeside(path), full = Path.Combine(ResultsOutput.ProjectRoot, folder);
            if (!Directory.Exists(full)) return list;
            foreach (string file in Directory.GetFiles(full, "*.json").OrderBy(f => f, StringComparer.Ordinal))
            {
                var entry = new Dictionary<string, object> { ["name"] = Path.GetFileNameWithoutExtension(file), ["file"] = folder + "/" + Path.GetFileName(file) };
                try
                {
                    var record = JObject.Parse(File.ReadAllText(file));
                    foreach (string k in new[] { "made", "rows", "objects", "fields", "connections" })
                        if (record[k] is JValue v) entry[k] = v.Value;
                }
                catch (Exception e) when (e is Newtonsoft.Json.JsonException || e is IOException) { entry["problem"] = "not readable: " + e.Message; }
                list.Add(entry);
            }
            return list;
        }

        /// <summary>One entry in words: "Positions: 20 rows, 200 objects, 2140 fields, 100 connections (2026-05-04 10:30:00)".</summary>
        public static string Told(Dictionary<string, object> entry)
            => entry.TryGetValue("problem", out var problem) ? $"{entry["name"]}: {problem}"
             : $"{entry["name"]}: " + string.Join(", ", new[] { "rows", "objects", "fields", "connections" }.Where(entry.ContainsKey).Select(k => $"{entry[k]} {k}")) +
               (entry.TryGetValue("made", out var made) ? $" ({made})" : "");
    }
}
