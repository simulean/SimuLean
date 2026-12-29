using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace SimuLean.Unity.Editor
{
    /// <summary>One layout of a scene's model: the edits that make it from the scene as saved (its base).</summary>
    public sealed class SceneLayout
    {
        public string Name, Note = "";
        /// <summary>The fingerprint of the model it was made on (<see cref="SimuLean.Serialization.ModelComparison.Fingerprint"/>).</summary>
        public string Base = "";
        /// <summary><c>simulean_apply</c> operations, each with <c>expects</c>: the type of the object it was written for.</summary>
        public JArray Operations = new JArray();
        /// <summary>What was changed by hand on the layout, done after the operations (<c>SceneEdits</c>); null: nothing.</summary>
        public JObject ByHand;
    }

    /// <summary>
    /// The layouts kept with a scene: <c>Layouts/&lt;scene&gt;/&lt;layout&gt;.json</c> beside it. The scene is the base and is
    /// never written here; a layout is read again and replayed on it when it is opened or studied.
    /// </summary>
    public static class LayoutFiles
    {
        public const string Folder = "Layouts";
        /// <summary>The name of the scene as saved, which no layout can take.</summary>
        public const string BaseName = "base";

        private static readonly Regex NamePattern = new Regex(@"^[A-Za-z0-9][A-Za-z0-9 _\-]*$");

        public static string FolderOf(string scenePath)
        {
            if (string.IsNullOrEmpty(scenePath)) throw new InvalidOperationException("The open scene is untitled: save it first (its layouts are kept beside it).");
            return Path.GetDirectoryName(scenePath).Replace('\\', '/') + "/" + Folder + "/" + Path.GetFileNameWithoutExtension(scenePath);
        }

        public static string CheckName(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) throw new ArgumentException("name: a layout needs a name.");
            if (name.Length > 64 || !NamePattern.IsMatch(name))
                throw new ArgumentException($"name: '{name}' is not a layout name: letters, digits, spaces, '_' and '-', starting with a letter or digit, at most 64.");
            if (string.Equals(name, BaseName, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"name: '{BaseName}' is the scene as saved, not a layout.");
            return name;
        }

        /// <summary>The names of the scene's layouts, in order.</summary>
        public static List<string> Names(string scenePath)
        {
            string full = Full(FolderOf(scenePath));
            return Directory.Exists(full)
                ? Directory.GetFiles(full, "*.json").Select(Path.GetFileNameWithoutExtension).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string>();
        }

        /// <summary>The layout's name as its file has it (any case), or null.</summary>
        public static string Find(string scenePath, string name)
            => Names(scenePath).FirstOrDefault(n => string.Equals(n, (name ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

        public static string PathOf(string scenePath, string name) => FolderOf(scenePath) + "/" + name + ".json";

        /// <summary>The prefab with the objects added by hand, beside the layout's file (only a layout that has some).</summary>
        public static string PartsOf(string scenePath, string name) => FolderOf(scenePath) + "/" + name + ".prefab";

        public static SceneLayout Read(string scenePath, string name)
        {
            string found = Find(scenePath, name)
                ?? throw new ArgumentException($"name: no layout '{name}' of this scene (layouts: {(Names(scenePath) is var all && all.Count > 0 ? string.Join(", ", all) : "none")})." +
                                               SimuLean.Serialization.NameSuggestions.DidYouMean(name ?? "", Names(scenePath)));
            string path = PathOf(scenePath, found);
            try
            {
                // a text that looks like a date stays the text it is
                var o = JsonConvert.DeserializeObject<JObject>(File.ReadAllText(Full(path)), new JsonSerializerSettings { DateParseHandling = DateParseHandling.None });
                if (!(o?["operations"] is JArray ops)) throw new JsonException("no \"operations\" list");
                return new SceneLayout { Name = found, Note = (string)o["note"] ?? "", Base = (string)o["base"] ?? "", Operations = ops, ByHand = o["byHand"] as JObject };
            }
            catch (JsonException e) { throw new ArgumentException($"{path} is not a layout file: {e.Message}."); }
        }

        /// <summary>Writes the layout; true when it replaced one of the same name.</summary>
        public static bool Write(string scenePath, SceneLayout layout)
        {
            string path = PathOf(scenePath, Find(scenePath, layout.Name) ?? CheckName(layout.Name));
            Directory.CreateDirectory(Path.GetDirectoryName(Full(path)));
            bool replaced = File.Exists(Full(path));
            var o = new JObject { ["name"] = layout.Name, ["note"] = layout.Note ?? "", ["base"] = layout.Base, ["operations"] = layout.Operations };
            if (layout.ByHand != null) o["byHand"] = layout.ByHand;
            File.WriteAllText(Full(path), o.ToString(Formatting.Indented).Replace("\r\n", "\n") + "\n");
            AssetDatabase.ImportAsset(path);
            string parts = Path.ChangeExtension(path, ".prefab");
            if (layout.ByHand?["added"] == null && File.Exists(Full(parts))) AssetDatabase.DeleteAsset(parts);   // written with the edits it had before
            return replaced;
        }

        /// <summary>Moves the layout's file to the operating system's trash.</summary>
        public static void Delete(string scenePath, string name)
        {
            string found = Find(scenePath, name) ?? throw new ArgumentException($"name: no layout '{name}' of this scene.");
            foreach (string path in new[] { PathOf(scenePath, found), PartsOf(scenePath, found) })
                if (File.Exists(Full(path)) && !AssetDatabase.MoveAssetToTrash(path)) throw new InvalidOperationException($"{path} could not be moved to the trash.");
            // the last one: the folders made for them go too, while there is nothing in them
            foreach (string folder in new[] { FolderOf(scenePath), Path.GetDirectoryName(FolderOf(scenePath)).Replace('\\', '/') })
                if (Directory.Exists(Full(folder)) && !Directory.EnumerateFileSystemEntries(Full(folder)).Any()) AssetDatabase.DeleteAsset(folder);
        }

        /// <summary>Gives the layout another name, its files with it.</summary>
        public static string Rename(string scenePath, string name, string newName)
        {
            var layout = Read(scenePath, name);
            string old = layout.Name;
            layout.Name = CheckName(newName);
            if (layout.Name == old) return old;
            bool sameFile = string.Equals(old, layout.Name, StringComparison.OrdinalIgnoreCase);
            if (!sameFile && Find(scenePath, layout.Name) is string taken) throw new ArgumentException($"There is already a layout '{taken}'.");
            var moved = new Stack<(string from, string to)>();
            void Move(string from, string to)
            {
                string error = AssetDatabase.MoveAsset(from, to);
                if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException($"The layout could not be renamed: {error}");
                moved.Push((from, to));
            }
            try
            {
                foreach (var pathOf in new Func<string, string, string>[] { PartsOf, PathOf })
                {
                    string from = pathOf(scenePath, old);
                    if (!File.Exists(Full(from))) continue;
                    if (sameFile)
                    {   // a change of case only: through a temporary name (the file system ignores case)
                        string between = pathOf(scenePath, layout.Name + "__renaming");
                        Move(from, between);
                        from = between;
                    }
                    Move(from, pathOf(scenePath, layout.Name));
                }
                Write(scenePath, layout);
            }
            catch
            {   // both files under the old name, or both under the new one
                while (moved.Count > 0) { var (from, to) = moved.Pop(); AssetDatabase.MoveAsset(to, from); }
                throw;
            }
            return layout.Name;
        }

        /// <summary>After a scene's folder was copied or moved with its files: the layouts under the scene's new name.</summary>
        internal static void SceneRenamed(string folder, string from, string to)
        {
            string old = folder + "/" + Folder + "/" + from;
            if (from == to || !AssetDatabase.IsValidFolder(old)) return;
            string error = "";
            if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
            {   // a change of case only: through a temporary name (the file system ignores case)
                error = AssetDatabase.RenameAsset(old, to + "__renaming");
                old = folder + "/" + Folder + "/" + to + "__renaming";
            }
            if (string.IsNullOrEmpty(error)) error = AssetDatabase.RenameAsset(old, to);
            if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException($"The layouts could not follow the scene: {error}");
        }

        /// <summary>Copies the layouts of <paramref name="scenePath"/> beside another scene.</summary>
        internal static void CopyTo(string scenePath, string otherScenePath)
        {
            string from = FolderOf(scenePath), to = FolderOf(otherScenePath);
            if (!AssetDatabase.IsValidFolder(from)) return;
            SimuLeanModels.EnsureFolder(Path.GetDirectoryName(to).Replace('\\', '/'));
            if (!AssetDatabase.CopyAsset(from, to)) throw new InvalidOperationException($"{from} could not be copied to {to}.");
        }

        /// <summary>What a file holds, or null when there is none.</summary>
        internal static byte[] Bytes(string path) => File.Exists(Full(path)) ? File.ReadAllBytes(Full(path)) : null;

        /// <summary>Makes the file hold <paramref name="bytes"/> (null: be gone), the same asset when it was there.</summary>
        internal static void PutBack(string path, byte[] bytes)
        {
            var now = Bytes(path);
            if (now == null && bytes == null || now != null && bytes != null && now.SequenceEqual(bytes)) return;
            if (bytes == null) { AssetDatabase.DeleteAsset(path); return; }
            File.WriteAllBytes(Full(path), bytes);
            AssetDatabase.ImportAsset(path);
        }

        private static string Full(string path) => Path.Combine(ResultsOutput.ProjectRoot, path);
    }
}
