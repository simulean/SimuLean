using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SimuLean.Rules;
using SimuLean.Serialization;
using SimuLean.Stochastics.Streams;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// A model as one file, <c>&lt;Model&gt;.simulean</c>, to send it and to open the one that somebody sends.
    /// <para>It is a zip: <c>model.json</c> (what it is, who made it, with which version and packs, and the size and SHA-256 of
    /// every file), <c>model/</c> (the model's folder, with the pieces that it uses from elsewhere in the project under
    /// <see cref="PiecesFolder"/>) and <c>rules/</c> (the choice rules that it names, which the project keeps in one place).</para>
    /// <para>Opening gives every asset a new GUID, as a duplicate has: any number of copies from one start live together, and none
    /// writes over a model. (A Unity package keeps the GUIDS, so a second copy would replace the first.) Everything is
    /// checked and made ready outside <c>Assets</c>, and is moved in at the end: a file that is refused leaves nothing.</para>
    /// Nothing here asks: <see cref="Look"/> and <see cref="Read"/> say what there is to ask about.
    /// </summary>
    public static class ModelFile
    {
        public const string Extension = "simulean";
        /// <summary>The form of the file: raised only when an older SimuLean could not open it.</summary>
        public const int Format = 1;
        public const string PiecesFolder = "Other files";

        /// <summary>The most a model may unpack to, and the most files it may have.</summary>
        internal static long MaxBytes = 2L * 1024 * 1024 * 1024;
        internal const int MaxFiles = 20000;

        private const string Manifest = "model.json", ModelPart = "model/", RulesPart = "rules/";
        private const string StagingRoot = "Temp/SimuLeanIn";   // short: Windows takes paths of 259 letters

        // ── what a model takes along ─────────────────────────────────────────

        /// <summary>What goes into the file of a model, and what does not.</summary>
        public sealed class Contents
        {
            public SimuLeanModels.Model Model { get; internal set; }
            /// <summary>The files of the model's folder, from it.</summary>
            public List<string> Files { get; } = new List<string>();
            /// <summary>Files of the project outside the folder that it uses, taken along: project path → place in the folder.</summary>
            public Dictionary<string, string> Pieces { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            /// <summary>The choice rules that it names (project paths).</summary>
            public List<string> Rules { get; } = new List<string>();
            public List<string> Packs { get; } = new List<string>();
            /// <summary>What it uses and stays behind: a sentence for each.</summary>
            public List<string> LeftOut { get; } = new List<string>();
            /// <summary>How many of its results are in the project's database.</summary>
            public int SavedResults { get; internal set; }

            // the texts with the paths of their data files put right, by the file's place in the folder
            internal readonly Dictionary<string, string> Texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Reads what the file of <paramref name="model"/>, as it is saved, takes along.</summary>
        public static Contents Look(SimuLeanModels.Model model)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            var found = new Contents { Model = model };
            string root = Full(model.Folder);
            foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                string rel = file.Substring(root.Length + 1).Replace('\\', '/');
                // what Unity does not see, and a model exported into its own folder
                if (rel.Split('/').Any(p => p.StartsWith(".") || p.EndsWith("~")) || rel.EndsWith(".tmp") || HasExtension(WithoutMeta(rel), "." + Extension)) continue;
                string subject = WithoutMeta(rel);
                if (IsRefusedCode(subject) || ModelReach.IsProgram(root + "/" + subject))
                {
                    if (subject == rel) found.LeftOut.Add($"{rel} (a model's file takes no programs)");
                    continue;
                }
                if (NotPlain(subject) is string why) throw new InvalidOperationException($"'{model.Name}' cannot be exported: {why}. Rename it, and export again.");
                found.Files.Add(rel);
            }

            string place = PiecesFolder;
            for (int i = 2; Directory.Exists(root + "/" + place); i++) place = PiecesFolder + " " + i;
            foreach (string rel in found.Files.Where(f => !f.EndsWith(".meta")))
                if (IsNamingText(root + "/" + rel, rel)) found.Texts[rel] = File.ReadAllText(root + "/" + rel);

            // what its scene and assets refer to
            var own = found.Files.Where(f => !f.EndsWith(".meta")).Select(f => model.Folder + "/" + f).ToArray();
            TakeWhatTheyUse(found, own, place);
            // and what is named in a text by its path: the files of its tables, those that a study or a layout puts in their place. A
            // piece that is taken may name others, until nothing new appears
            var reach = new ModelReach();
            var read = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (string rel; (rel = found.Texts.Keys.FirstOrDefault(k => !read.Contains(k))) != null;)
            {
                read.Add(rel);
                var values = HasExtension(rel, ".json") ? ValuesInText.OfJson(found.Texts[rel]) : ValuesInText.OfAsset(found.Texts[rel]);
                found.Texts[rel] = values.With(v => DataPath(found, v, place));
                foreach (var planner in reach.PlannersIn(values)) Leave(found, $"the planner '{planner.Name}' (a program registered on this computer, which whoever opens the model needs)");
            }
            // the packs that it names by the id of a library model, and those of the example it comes from
            foreach (string id in found.Texts.Values.SelectMany(LibraryIdsIn).Distinct())
                AddPack(found, LibraryModels.PackOf(id));
            foreach (string pack in PackContents.PacksOfScene(model.CopiedFrom)) AddPack(found, pack);

            var naming = found.Texts.Values.Concat(found.Files.Where(f => HasExtension(f, ".cs")).Select(f => File.ReadAllText(root + "/" + f))).ToList();
            foreach (string rule in RulesOf(naming)) found.Rules.Add(rule);
            if (found.Texts.Values.Any(ReadsDatabase)) Leave(found, FromDatabase);
            found.LeftOut.Sort(StringComparer.Ordinal);
            found.Packs.Sort(StringComparer.Ordinal);
            string database = ResultsOutput.StoreOverride ?? ResultsOutput.DatabasePath(ResultsOutput.ProjectRoot);
            if (File.Exists(database)) found.SavedResults = ResultsOutput.Store(ResultsOutput.ProjectRoot).List(model.Name).Count;
            return found;
        }

        internal static IEnumerable<string> LibraryIdsIn(string text) => LibraryId.Matches(text).Cast<Match>().Select(m => m.Value);

        private static void AddPack(Contents found, string pack)
        {
            if (!string.IsNullOrEmpty(pack) && pack != SimuLeanPacks.Core && PackInstaller.IsPackName(pack) && !found.Packs.Contains(pack)) found.Packs.Add(pack);
        }

        // the assets of the project that those refer to
        private static void TakeWhatTheyUse(Contents found, string[] assets, string place)
        {
            foreach (string used in AssetDatabase.GetDependencies(assets, true))
            {
                if (used.StartsWith(found.Model.Folder + "/", StringComparison.OrdinalIgnoreCase) || !used.StartsWith("Assets/", StringComparison.Ordinal)) continue;
                AddPack(found, PackContents.PackOfAsset(used));
                if (!IsSimuLeans(used)) Take(found, used, place);
            }
        }

        private static void Take(Contents found, string path, string place)
        {
            if (found.Pieces.ContainsKey(path)) return;
            if (HasExtension(path, ".cs") || IsRefusedCode(path)) { Leave(found, path + " (code of the project, outside the model's folder)"); return; }
            if (!File.Exists(Full(path))) return;   // a folder
            if (ModelReach.IsProgram(Full(path))) { Leave(found, path + " (a model's file takes no programs)"); return; }
            string to = place + "/" + (path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ? path.Substring("Assets/".Length) : path);
            if (NotPlain(to) != null) { Leave(found, path + " (its name is not one that every computer takes)"); return; }
            found.Pieces[path] = to;
            if (IsNamingText(Full(path), to)) found.Texts[to] = File.ReadAllText(Full(path));
        }

        private static void Leave(Contents found, string what) { if (!found.LeftOut.Contains(what)) found.LeftOut.Add(what); }

        // SimuLean's own: whoever opens the file has it
        private static bool IsSimuLeans(string path)
            => new[] { "Assets/SimuLean.", "Assets/Docs/", "Assets/NuGet/", "Assets/Packages/", "Assets/Plugins/", "Assets/SampleSceneAssets/", "Assets/SimEvents.cs" }
                .Any(r => path.StartsWith(r, StringComparison.OrdinalIgnoreCase))
               && !path.StartsWith(SimuLeanModels.ModelsFolder + "/", StringComparison.OrdinalIgnoreCase)
               && !(path.StartsWith(RulesFolder + "/", StringComparison.OrdinalIgnoreCase) && !path.StartsWith(RuleExamples, StringComparison.OrdinalIgnoreCase));

        /// <summary>Where the project keeps its choice rules (a test gives another, so that no script is compiled in the middle of a run).</summary>
        internal static string RulesFolder = SimuLeanCommands.RulesFolder;
        private static string RuleExamples => RulesFolder + "/Examples/";

        // (only from the start of a word: a mesh kept in a scene is one word of a million letters, and a try from each of them never ends)
        private static readonly Regex LibraryId = new Regex(@"(?<![\w\-])[A-Za-z][\w\-]*(?:/[\w\-]+)+\.(?:fbx|prefab)");

        // the fields that name a data file, or a database; a study, a scenario or a layout may name one in any other
        private static readonly HashSet<string> DataFields = new HashSet<string> { "fileName", "skuTableFile", "tableSource", "tableDatabase", "databasePath" };
        private static readonly Regex DataFile = new Regex(@"\.(?:csv|data|tsv|txt|json|xlsx?|db3?|sqlite3?)\s*$", RegexOptions.IgnoreCase);

        /// <summary>The value of a field that names a data file, as it goes into the file: a file of the project by its path from
        /// it, whatever the path typed was; one from outside the project stays there, as it may have been kept apart on purpose.</summary>
        private static string DataPath(Contents found, ValuesInText.Value written, string place)
        {
            string value = written.Text, full = null, part = "";
            if (!DataFields.Contains(written.Field) && !DataFile.IsMatch(value) && !value.StartsWith("sql:", StringComparison.OrdinalIgnoreCase) && !value.StartsWith("naval:", StringComparison.OrdinalIgnoreCase)) return null;
            // a table source: what is read of a file, and then the file; or of a table of the database, or a query
            var source = Regex.Match(value, @"^\s*(?:(naval:[^:]*:)(.*)$|(sql:))", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (source.Groups[3].Success) { Leave(found, FromDatabase); return null; }
            if (source.Success) { part = source.Groups[1].Value; value = source.Groups[2].Value; }
            if (string.IsNullOrWhiteSpace(value) || value.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
            foreach (string candidate in new[] { value, Path.Combine(ResultsOutput.ProjectRoot, value), Path.Combine(UnityEngine.Application.dataPath, value) })
                if (File.Exists(candidate)) { full = Path.GetFullPath(candidate).Replace('\\', '/'); break; }
            if (full == null)
            {
                if (part.Length > 0) Leave(found, FromDatabase);
                return null;
            }
            string project = Path.GetFullPath(ResultsOutput.ProjectRoot).Replace('\\', '/').TrimEnd('/') + "/";
            if (!full.StartsWith(project, StringComparison.OrdinalIgnoreCase))
            {
                Leave(found, value + " (a data file outside the project)");
                return null;
            }
            if (full == Path.GetFullPath(ResultsOutput.DatabasePath(ResultsOutput.ProjectRoot)).Replace('\\', '/')) { Leave(found, FromDatabase); return null; }
            string path = full.Substring(project.Length);
            if (path.StartsWith(found.Model.Folder + "/", StringComparison.OrdinalIgnoreCase)) return part + path;
            if (!IsSimuLeans(path))
            {
                Take(found, path, place);
                if (path.StartsWith("Assets/", StringComparison.Ordinal)) TakeWhatTheyUse(found, new[] { path }, place);
            }
            return part + (found.Pieces.TryGetValue(path, out string to) ? found.Model.Folder + "/" + to : path);
        }

        private const string FromDatabase = "the tables of the project's database that it reads";

        // a table with a query
        private static bool ReadsDatabase(string text)
            => Regex.Split(text, @"(?m)^--- ").Any(o => o.Contains("\n  readFileAtRun: ") && Regex.IsMatch(o, $@"(?m)^  source: {(int)Serialization.DataSourceKind.Sql}\r?$"));

        /// <summary>The project's own choice rules (not the examples of SimuLean) that those texts name, and what these name in turn.</summary>
        private static List<string> RulesOf(List<string> texts)
        {
            var taken = new List<string>();
            if (!Directory.Exists(Full(RulesFolder))) return taken;
            var rules = new List<(string path, string code, List<string> types)>();
            foreach (string file in Directory.GetFiles(Full(RulesFolder), "*.cs", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                string path = RulesFolder + file.Substring(Full(RulesFolder).Length).Replace('\\', '/');
                if (path.StartsWith(RuleExamples, StringComparison.OrdinalIgnoreCase)) continue;
                string code = File.ReadAllText(file);
                rules.Add((path, code, TypesIn(code).Select(t => t.name).ToList()));
            }
            for (int i = 0; i < texts.Count; i++)
                foreach (var rule in rules.Where(r => !taken.Contains(r.path) && r.types.Any(n => Regex.IsMatch(texts[i], @"\b" + n + @"\b"))).ToList())
                {
                    taken.Add(rule.path);
                    texts.Add(rule.code);
                }
            taken.Sort(StringComparer.Ordinal);
            return taken;
        }

        // ── export ───────────────────────────────────────────────────────────

        /// <summary>Writes <paramref name="model"/>, as it is saved, to <paramref name="file"/> (replaced when it is there); what was put in.</summary>
        public static Contents Export(SimuLeanModels.Model model, string file) { var c = Look(model); Export(c, file); return c; }

        /// <summary>Writes what <see cref="Look"/> found to <paramref name="file"/>.</summary>
        public static void Export(Contents contents, string file)
        {
            var model = contents.Model;
            string root = Full(model.Folder);
            var sources = new List<(string entry, string from, string text)>();
            foreach (string rel in contents.Files) sources.Add((ModelPart + rel, root + "/" + rel, contents.Texts.TryGetValue(rel, out string t) ? t : null));
            foreach (var piece in contents.Pieces)
            {
                string from = Full(piece.Key);
                sources.Add((ModelPart + piece.Value, from, contents.Texts.TryGetValue(piece.Value, out string t) ? t : null));
                if (File.Exists(from + ".meta")) sources.Add((ModelPart + piece.Value + ".meta", from + ".meta", null));
            }
            foreach (string rule in contents.Rules) sources.Add((RulesPart + Path.GetFileName(rule), Full(rule), null));
            if (sources.GroupBy(s => s.entry, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is var twice && twice != null)
                throw new InvalidOperationException($"'{model.Name}' cannot be exported: two of its files have the name '{twice.Key.Substring(twice.Key.IndexOf('/') + 1)}'. Rename one, and export again.");
            if (sources.Count > MaxFiles || sources.Sum(s => new FileInfo(s.from).Length) > MaxBytes)
                throw new InvalidOperationException($"'{model.Name}' cannot be exported: it is too large for one file (at most {MaxFiles} files and {PackInstaller.Megabytes(MaxBytes)}).");

            string partial = file + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".partial";
            try
            {
                using (var zip = new ZipArchive(File.Create(partial), ZipArchiveMode.Create, false, Encoding.UTF8))
                {
                    var files = new JArray();
                    foreach (var (entry, from, text) in sources)
                    {
                        byte[] bytes = text != null ? new UTF8Encoding(false).GetBytes(text) : BytesOf(from);
                        using (var to = zip.CreateEntry(entry, CompressionLevel.Optimal).Open()) to.Write(bytes, 0, bytes.Length);
                        files.Add(new JObject { ["path"] = entry, ["size"] = bytes.LongLength, ["sha256"] = Hash(bytes) });
                    }
                    var manifest = new JObject
                    {
                        ["format"] = Format, [SimuLeanVersion.Key] = SimuLeanVersion.Current, [SimuLeanVersion.RandomKey] = DefaultRandomEngine.Algorithm,
                        ["name"] = model.Name, ["title"] = model.DisplayName,
                        ["author"] = model.Card != null ? model.Card.author ?? "" : "", ["folder"] = model.Folder,
                        ["packs"] = new JArray(contents.Packs), ["files"] = files,
                    };
                    byte[] json = Encoding.UTF8.GetBytes(manifest.ToString(Formatting.Indented));
                    using (var to = zip.CreateEntry(Manifest, CompressionLevel.Optimal).Open()) to.Write(json, 0, json.Length);
                }
                PackArchive.Patiently(() => { if (File.Exists(file)) File.Delete(file); File.Move(partial, file); });
            }
            finally { if (File.Exists(partial)) File.Delete(partial); }
        }

        // (a database may be open)
        private static byte[] BytesOf(string file)
        {
            using (var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var to = new MemoryStream();
                from.CopyTo(to);
                return to.ToArray();
            }
        }

        // ── open ─────────────────────────────────────────────────────────────

        /// <summary>A file that was read and checked, before anything of it is in the project. Disposing it forgets it.</summary>
        public sealed class Incoming : IDisposable
        {
            public string File { get; internal set; }
            public string Name { get; internal set; }
            public string Title { get; internal set; }
            /// <summary>The name that it opens under when it is free: the file's when somebody gave it one of its own, so that the works
            /// of a whole class can be told apart, else the model's.</summary>
            public string OpensAs { get; internal set; }
            public string Author { get; internal set; }
            /// <summary>The version of SimuLean that it was exported with.</summary>
            public string MadeWith { get; internal set; }
            /// <summary>What its scene holds that this version no longer has (<see cref="OldModels.InText"/>).</summary>
            public List<string> OldNames { get; } = new List<string>();
            public List<string> Packs { get; } = new List<string>();
            public List<string> MissingPacks => Packs.Where(p => !LibraryModels.IsInstalled(p)).ToList();
            /// <summary>Whether it comes from a later version than this one.</summary>
            public bool IsNewer => Version.TryParse(MadeWith, out var made) && Version.TryParse(RunnerRelease.Version, out var here) && made > here;
            /// <summary>Its code that would come into the project (file names).</summary>
            public List<string> Code { get; } = new List<string>();
            /// <summary>Its code that the project has under the same name with another text: the project's is the one used.</summary>
            public List<string> OtherCode { get; } = new List<string>();

            /// <summary>What it would make this computer start or reach by itself, without code (a line for each): for the person to
            /// accept, as code is.</summary>
            public List<string> Does { get; } = new List<string>();
            /// <summary>What was taken out of it, as no model has to say it (a sentence for each).</summary>
            public List<string> TakenOut { get; } = new List<string>();

            /// <summary>Whether that code is known to compile in this project (a file whose code does not is refused).</summary>
            public bool CodeCompiles { get; internal set; }

            internal string Folder, Staging;
            // code of the model's folder that the project has already → the GUID of the project's
            internal readonly Dictionary<string, string> Had = new Dictionary<string, string>();
            internal readonly List<string> Rules = new List<string>();
            // the files of the model, from its folder, as they were sent
            internal readonly List<string> Paths = new List<string>();
            // those that are neither a text of Unity nor a .meta (told before they come in: Unity may write them again as text)
            internal readonly List<string> Unread = new List<string>();

            public void Dispose()
            {
                try { if (Directory.Exists(Staging)) Directory.Delete(Staging, true); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { /* Unity empties Temp when it closes */ }
            }
        }

        /// <summary>Reads and checks <paramref name="file"/>, and unpacks it outside <c>Assets</c>. An <see cref="InvalidDataException"/>
        /// says, for a person, why it cannot be opened.</summary>
        public static Incoming Read(string file)
        {
            string shown = Path.GetFileName(file ?? "");
            if (!File.Exists(file)) throw new InvalidDataException($"There is no file '{shown}'.");
            if (new FileInfo(file).Length > MaxBytes) throw new InvalidDataException($"'{shown}' is too large to be a model: at most {PackInstaller.Megabytes(MaxBytes)}.");
            string staging;
            do staging = Full(StagingRoot + "/" + Guid.NewGuid().ToString("N").Substring(0, 4)); while (Directory.Exists(staging));
            var incoming = new Incoming { File = file, Staging = staging };
            InvalidDataException Damaged() => new InvalidDataException($"'{shown}' is damaged or incomplete: ask for it again.");
            InvalidDataException Refused(string why) => new InvalidDataException($"'{shown}' was not opened: {why}.");
            try
            {
                using (var stream = File.OpenRead(file))
                {
                    var start = new byte[2];
                    if (stream.Read(start, 0, 2) < 2 || start[0] != 'P' || start[1] != 'K') throw new InvalidDataException($"'{shown}' is not a model exported from SimuLean.");
                    stream.Position = 0;
                    using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, false, Encoding.UTF8))
                    {
                        var about = zip.GetEntry(Manifest) ?? throw new InvalidDataException($"'{shown}' is not a model exported from SimuLean.");
                        var listed = ReadManifest(about, incoming, shown, Damaged, Refused);
                        Unpack(zip, incoming, listed, Damaged, Refused);
                    }
                }
                string scene = $"{incoming.Staging}/model/{incoming.Name}.unity";
                if (!File.Exists(scene) || !IsNamingText(scene, "")) throw Damaged();
                if (LookAtFiles(incoming) is string refused) throw Refused(refused);
                FindCode(incoming);
                if (CompileError(incoming) is string error) throw Refused(error);
                return incoming;
            }
            catch (Exception e)
            {
                incoming.Dispose();
                if (e is InvalidDataException && e.Message.Contains("'" + shown + "'")) throw;
                // of the zip itself, of its text, or a path that is a file in one place and a folder in another
                if (e is InvalidDataException || e is JsonException || e is NotSupportedException || e is ArgumentException || e is EndOfStreamException || e is FormatException || e is InvalidCastException || e is OverflowException) throw Damaged();
                if (e is IOException || e is UnauthorizedAccessException) throw new InvalidDataException($"'{shown}' could not be read: {e.Message}", e);
                throw;
            }
        }

        private static Dictionary<string, (long size, string hash)> ReadManifest(ZipArchiveEntry about, Incoming incoming, string shown, Func<Exception> damaged, Func<string, Exception> refused)
        {
            var bytes = new MemoryStream();
            using (var from = about.Open()) Copy(from, bytes, 16 * 1024 * 1024, damaged);
            // (a text that looks like a date stays the text it is)
            var json = JsonConvert.DeserializeObject<JObject>(Encoding.UTF8.GetString(bytes.ToArray()), new JsonSerializerSettings { DateParseHandling = DateParseHandling.None, MaxDepth = 16 })
                       ?? throw damaged();
            incoming.MadeWith = OneLine((string)json[SimuLeanVersion.Key], 32);
            int format = (int?)json["format"] ?? throw damaged();
            if (format > Format)
                throw refused($"it was made with SimuLean {incoming.MadeWith}, in a form that yours ({RunnerRelease.Version}) does not know. Update SimuLean, and open it again");
            incoming.Name = (string)json["name"] ?? "";
            if (!SimuLeanModels.IsName(incoming.Name)) throw refused("the name of its model is not one that a model can have");
            incoming.OpensAs = NameFrom(Path.GetFileNameWithoutExtension(shown), incoming.Name);
            incoming.Title = OneLine((string)json["title"], 80);
            if (incoming.Title.Length == 0) incoming.Title = incoming.Name;
            incoming.Author = OneLine((string)json["author"], 80);
            incoming.Folder = (string)json["folder"] ?? "";
            if (NotPlain(incoming.Folder) != null || !incoming.Folder.StartsWith("Assets/", StringComparison.Ordinal)) throw damaged();
            foreach (var pack in (JArray)json["packs"] ?? new JArray())
            {
                if (!PackInstaller.IsPackName((string)pack)) throw damaged();
                if (!incoming.Packs.Contains((string)pack)) incoming.Packs.Add((string)pack);
            }
            var listed = new Dictionary<string, (long, string)>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var f in (JArray)json["files"] ?? throw damaged())
            {
                string path = (string)f["path"] ?? "";
                CheckEntry(path, refused);
                if (listed.ContainsKey(path)) throw refused($"it has the file '{path}' twice");
                long size = (long)f["size"];
                if (size < 0) throw damaged();
                listed[path] = (size, (string)f["sha256"] ?? "");
                if (listed.Count > MaxFiles || size > MaxBytes || (total += size) > MaxBytes) throw refused($"it is too large (at most {MaxFiles} files and {PackInstaller.Megabytes(MaxBytes)})");
            }
            return listed;
        }

        /// <summary>Refuses an entry whose path is not a plain one of the model's folder or a rule: nothing is ever written elsewhere.</summary>
        private static void CheckEntry(string path, Func<string, Exception> refused)
        {
            string rel = path.StartsWith(ModelPart, StringComparison.Ordinal) ? path.Substring(ModelPart.Length)
                       : path.StartsWith(RulesPart, StringComparison.Ordinal) ? path.Substring(RulesPart.Length) : null;
            if (rel == null) throw refused($"it has a file outside the model's folder, '{Printable(path)}'");
            if (NotPlain(rel) is string why) throw refused(why);
            if (IsRefusedCode(WithoutMeta(rel))) throw refused($"it brings a program, '{Printable(rel)}', which a model never does");
            if (path.StartsWith(RulesPart, StringComparison.Ordinal) && (rel.Contains("/") || !HasExtension(rel, ".cs"))) throw refused($"'{Printable(rel)}' is not a choice rule");
        }

        private static void Unpack(ZipArchive zip, Incoming incoming, Dictionary<string, (long size, string hash)> listed, Func<Exception> damaged, Func<string, Exception> refused)
        {
            incoming.Paths.AddRange(listed.Keys.Where(k => k.StartsWith(ModelPart, StringComparison.Ordinal)).Select(k => k.Substring(ModelPart.Length)));
            // told before, since what Windows says of it is that there is no such folder
            if (TooLong(incoming, FreeName(incoming)) is string far) throw refused(far);
            if (TooLong(listed.Keys, Path.GetFullPath(incoming.Staging) + "/") is string here) throw refused(here);
            var left = new HashSet<string>(listed.Keys, StringComparer.OrdinalIgnoreCase);
            Directory.CreateDirectory(incoming.Staging);
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName == Manifest) continue;
                CheckEntry(entry.FullName, refused);
                if (!left.Remove(entry.FullName)) throw damaged();
                var (size, hash) = listed[entry.FullName];
                string to = Path.GetFullPath(Path.Combine(incoming.Staging, entry.FullName));
                if (!to.StartsWith(Path.GetFullPath(incoming.Staging) + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw refused("it has a file outside the model's folder");
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                using (var from = entry.Open())
                using (var file = File.Create(to)) Copy(from, file, size, damaged);
                if (new FileInfo(to).Length != size || Hash(to) != hash) throw damaged();
            }
            if (left.Count > 0) throw damaged();
        }

        /// <summary>Looks at every file of the model: what it would do by itself (<see cref="ModelReach"/>), taking out what no model has to
        /// say, and what it holds that this version no longer has (<see cref="OldModels"/>). Why it is refused, or null.</summary>
        private static string LookAtFiles(Incoming incoming)
        {
            var reach = new ModelReach();
            string model = incoming.Staging + "/model";
            foreach (string file in Directory.GetFiles(incoming.Staging, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                if (ModelReach.IsProgram(file)) return $"it brings a program, '{Printable(Path.GetFileName(file))}', which a model never does";
                if (!file.Replace('\\', '/').StartsWith(model + "/", StringComparison.Ordinal)) continue;
                string rel = file.Substring(model.Length + 1).Replace('\\', '/');
                bool names = IsNamingText(file, rel), json = HasExtension(rel, ".json");
                reach.LookAt(rel);
                if (!names && (HasExtension(rel, ".unity") || HasExtension(rel, ".prefab"))) return $"its file '{Printable(rel)}' is not saved as text, and cannot be checked";
                if (!names && !HasExtension(rel, ".meta")) { incoming.Unread.Add(rel); continue; }
                string text = File.ReadAllText(file), now = reach.LookAt(Printable(rel), text, names && json);
                if (reach.Refused != null) return reach.Refused;
                if (HasExtension(rel, ".unity") || HasExtension(rel, ".prefab")) incoming.OldNames.AddRange(OldModels.InText(now.Split('\n').Select(l => l.TrimEnd('\r'))));
                if (now != text) File.WriteAllText(file, now, new UTF8Encoding(false));
            }
            incoming.Does.AddRange(reach.Does);
            incoming.TakenOut.AddRange(reach.TakenOut);
            return null;
        }

        /// <summary>The name that it opens under: its own, or the first numbered one that no model has, nor another scene or the layouts of
        /// another scene in its own folder.</summary>
        private static string FreeName(Incoming incoming)
        {
            var inside = new HashSet<string>(incoming.Paths.Where(p => p.EndsWith(".unity", StringComparison.OrdinalIgnoreCase) && !p.Contains("/")).Select(p => p.Substring(0, p.Length - 6))
                .Concat(incoming.Paths.Where(p => p.StartsWith(LayoutFiles.Folder + "/", StringComparison.OrdinalIgnoreCase)).Select(p => p.Split('/')[1]).Select(WithoutMeta)), StringComparer.OrdinalIgnoreCase);
            inside.Remove(incoming.Name);
            string start = SimuLeanModels.IsName(incoming.OpensAs + "_99") ? incoming.OpensAs : incoming.OpensAs.Substring(0, LongestName).TrimEnd();
            bool Free(string n) => SimuLeanModels.FreeName(n) == n && !Directory.Exists(Full(SimuLeanModels.ModelsFolder + "/" + n)) && !inside.Contains(n);
            if (Free(start)) return start;
            for (int i = 2; ; i++) if (Free($"{start}_{i}")) return $"{start}_{i}";
        }

        /// <summary>Why the files of the model would not fit in a path of Windows once it is called <paramref name="name"/>, or null.</summary>
        private static string TooLong(Incoming incoming, string name)
            => TooLong(incoming.Paths.Select(p => Renamed(p, incoming.Name, name)), Path.GetFullPath(Full(SimuLeanModels.ModelsFolder)) + "/" + name + "/");

        private static string TooLong(IEnumerable<string> paths, string place)
        {
            if (Path.DirectorySeparatorChar != '\\') return null;
            // Unity writes a .meta beside each one; a folder takes less, for the names in it
            string far = paths.FirstOrDefault(p => place.Length + WithoutMeta(p).Length + ".meta".Length > 259 || place.Length + Math.Max(0, p.LastIndexOf('/')) > 247);
            return far == null ? null : $"the path of its file '{Printable(far)}' would be too long for Windows. Move your project to a folder with a shorter path, such as C:/SimuLean, and open it again";
        }

        // a file of the model, once its scene is called so
        private static string Renamed(string path, string from, string to)
        {
            if (path == from + ".unity" || path == from + ".unity.meta") return to + path.Substring(from.Length);
            string layouts = LayoutFiles.Folder + "/" + from;
            return path == layouts + ".meta" || path.StartsWith(layouts + "/", StringComparison.Ordinal) ? LayoutFiles.Folder + "/" + to + path.Substring(layouts.Length) : path;
        }

        // never more than what was said, whatever the archive says of itself
        private static void Copy(Stream from, Stream to, long most, Func<Exception> damaged)
        {
            var buffer = new byte[81920];
            for (int n; (n = from.Read(buffer, 0, buffer.Length)) > 0;)
            {
                if ((most -= n) < 0) throw damaged();
                to.Write(buffer, 0, n);
            }
        }

        // what is added to a second file of the same name when it is saved or copied, in the languages that write it so
        private static readonly Regex Again = new Regex(@"(?:\s*\(\d+\)|\s*-\s*(?:cop(?:y|ia|ie)|kopie)|\s+copy(?: \d+)?)\s*$", RegexOptions.IgnoreCase);

        /// <summary>The name of the model of a file called <paramref name="file"/>: that of the file, without what a mail program, a
        /// learning platform or the system adds; the model's own when that is all there is.</summary>
        internal static string NameFrom(string file, string model)
        {
            string name = file.Replace("%20", " ").Replace('+', ' ').Trim();
            while (!Same(name, model) && Again.IsMatch(name)) name = Again.Replace(name, "");
            // letters with an accent without it, and what a folder does not take as _
            name = string.Concat(name.Normalize(NormalizationForm.FormD).Where(c => char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark));
            name = Regex.Replace(Regex.Replace(name, @"[^A-Za-z0-9 _\-]+", "_"), @"^[^A-Za-z0-9]+|[ _\-]+$", "");
            if (name.Length > LongestName) name = name.Substring(0, LongestName).TrimEnd(' ', '_', '-');
            return Same(name, model) || !SimuLeanModels.IsName(name) || PackArchive.IsDevice(name) ? model : name;
        }

        private const int LongestName = 60;   // room for a number after it

        // (a mail program may write a space as _)
        private static bool Same(string a, string b) => string.Equals(a.Replace(' ', '_'), b.Replace(' ', '_'), StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Why the code that comes would stop the project, or null. Unity compiles all the scripts of an assembly together, so one that
        /// fails leaves the project without any: here the assembly is compiled with the new files, to a folder that goes, with Unity's
        /// own compiler, which runs none of it. When that cannot be told (no compiler where it is looked for, or the project has errors
        /// of its own), <see cref="Incoming.CodeCompiles"/> stays false.
        /// </summary>
        private static string CompileError(Incoming incoming)
        {
            var groups = new List<(string assembly, List<string> files)>();
            if (incoming.Rules.Count > 0) groups.Add((RulesAssembly, incoming.Rules));
            string model = Path.GetFullPath(incoming.Staging + "/model"), folder = SimuLeanModels.ModelsFolder + "/" + incoming.OpensAs;
            groups.AddRange(Directory.GetFiles(model, "*.cs", SearchOption.AllDirectories).Where(f => !incoming.Had.Keys.Any(h => Path.GetFullPath(h) == Path.GetFullPath(f)))
                .GroupBy(f => Path.GetFileNameWithoutExtension(CompilationPipeline.GetAssemblyNameFromScriptPath(folder + Path.GetFullPath(f).Substring(model.Length).Replace('\\', '/')) ?? ""))
                .OrderBy(g => g.Key.EndsWith("-Editor") ? 1 : 0).Select(g => (g.Key, g.ToList())));
            if (groups.Count == 0) return null;
            var made = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, files) in groups)
            {
                var assembly = CompilationPipeline.GetAssemblies(AssembliesType.Editor).FirstOrDefault(a => a.name == name);
                if (assembly == null || !(Compile(assembly, files, made, incoming.Staging) is List<(string file, string error)> errors)) return null;
                var own = errors.FirstOrDefault(e => files.Any(f => Path.GetFullPath(f) == e.file));
                if (own.file == null && errors.Count > 0 || own.file != null && errors.Any(e => !files.Any(f => Path.GetFullPath(f) == e.file))) return null;   // not of the new files alone
                if (own.file != null) return $"its code {Path.GetFileName(own.file)} does not compile here, and would stop your whole project ({OneLine(own.error, 200)}). Ask who sent it to correct it";
            }
            incoming.CodeCompiles = true;
            return null;
        }

        private const string RulesAssembly = "SimuLean.UserLogic";

        // the errors of compiling an assembly with more files, or null when it could not be done
        private static List<(string file, string error)> Compile(UnityEditor.Compilation.Assembly assembly, List<string> more, Dictionary<string, string> made, string staging)
        {
            string sdk = new[] { "DotNetSdk", "Resources/Scripting/DotNetSdk" }.Select(p => Path.Combine(EditorApplication.applicationContentsPath, p)).FirstOrDefault(Directory.Exists);
            string compiler = sdk == null ? null : Directory.GetFiles(sdk, "csc.dll", SearchOption.AllDirectories).FirstOrDefault(f => Path.GetFileName(Path.GetDirectoryName(f)) == "bincore");
            string host = sdk == null ? null : new[] { "dotnet.exe", "dotnet" }.Select(n => Path.Combine(sdk, n)).FirstOrDefault(File.Exists);
            if (compiler == null || host == null) return null;
            string output = Path.GetFullPath($"{staging}/{assembly.name}.dll"), orders = Path.GetFullPath($"{staging}/{assembly.name}.rsp");
            var lines = new List<string> { "-nologo", "-noconfig", "-nostdlib+", "-target:library", "-warn:0", "-langversion:9.0", "-utf8output", "-preferreduilang:en", $"-out:\"{output}\"" };
            if (assembly.compilerOptions.AllowUnsafeCode) lines.Add("-unsafe+");
            lines.Add("-define:" + string.Join(";", assembly.defines));
            lines.AddRange(assembly.allReferences.Select(r => $"-r:\"{(made.TryGetValue(Path.GetFileName(r), out string mine) ? mine : Path.GetFullPath(r))}\""));
            lines.AddRange(assembly.sourceFiles.Concat(more).Select(f => $"\"{Path.GetFullPath(f)}\""));
            File.WriteAllLines(orders, lines);
            var start = new System.Diagnostics.ProcessStartInfo(host, $"\"{compiler}\" -noconfig \"@{orders}\"")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = ResultsOutput.ProjectRoot };
            try
            {
                using (var run = System.Diagnostics.Process.Start(start))
                {
                    var said = run.StandardOutput.ReadToEndAsync();
                    if (!run.WaitForExit(120000)) { run.Kill(); return null; }
                    var errors = Regex.Matches(said.Result, @"(?m)^(.+?)(\(\d+,\d+\)): error (CS\d+: .*?)\r?$").Cast<Match>()
                                      .Select(m => (Path.GetFullPath(m.Groups[1].Value), m.Groups[2].Value + " " + m.Groups[3].Value)).ToList();
                    if (errors.Count == 0 && run.ExitCode != 0) return null;
                    made[assembly.name + ".dll"] = output;
                    return errors;
                }
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is IOException || e is InvalidOperationException) { return null; }
        }

        // which of its code comes in: a second class of the same name would stop the whole project from compiling
        private static void FindCode(Incoming incoming)
        {
            string model = incoming.Staging + "/model", rules = incoming.Staging + "/rules";
            foreach (string file in Directory.GetFiles(model, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                if (HasExtension(file, ".py")) { incoming.Code.Add(Path.GetFileName(file)); continue; }
                if (!HasExtension(file, ".cs")) continue;
                string here = Here(file, out bool same);
                if (here == null) { incoming.Code.Add(Path.GetFileName(file)); continue; }
                incoming.Had[file] = here.Length > 0 ? AssetDatabase.AssetPathToGUID(here) : "";
                if (!same) incoming.OtherCode.Add(Path.GetFileName(file));
            }
            if (!Directory.Exists(rules)) return;
            foreach (string file in Directory.GetFiles(rules, "*.cs").OrderBy(f => f, StringComparer.Ordinal))
            {
                string here = Here(file, out bool same);
                if (here == null) { incoming.Code.Add(Path.GetFileName(file)); incoming.Rules.Add(file); }
                else if (!same) incoming.OtherCode.Add(Path.GetFileName(file));
            }
        }

        // the project's script that declares one of the classes of that file ("" = compiled, its file not found), or null
        private static string Here(string file, out bool same)
        {
            string text = File.ReadAllText(file);
            var types = TypesIn(text);
            var scripts = AssetDatabase.FindAssets("t:MonoScript " + Path.GetFileNameWithoutExtension(file), new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath);
            if (File.Exists(Full(RulesFolder + "/" + Path.GetFileName(file)))) scripts = scripts.Prepend(RulesFolder + "/" + Path.GetFileName(file));
            foreach (string path in scripts.ToList())
            {
                if (!string.Equals(Path.GetFileName(path), Path.GetFileName(file), StringComparison.OrdinalIgnoreCase)) continue;
                string other = File.ReadAllText(Full(path));
                same = other.Replace("\r", "") == text.Replace("\r", "");
                if (same || TypesIn(other).Intersect(types).Any()) return path;
            }
            same = false;
            string compiled = Path.GetFullPath(Full("Library/ScriptAssemblies"));
            bool Has((string space, string name) t) => ChoiceRules.Find(t.name) != null || AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location) && Path.GetFullPath(a.Location).StartsWith(compiled, StringComparison.OrdinalIgnoreCase))
                .Any(a => a.GetType(t.space.Length > 0 ? t.space + "." + t.name : t.name, false) != null);
            return types.Any(Has) ? "" : null;
        }

        private static readonly Regex Remarks = new Regex(@"//[^\r\n]*|/\*.*?\*/|""(?:\\.|[^""\\\r\n])*""", RegexOptions.Singleline);

        /// <summary>The types that a C# text declares, with the first namespace in it.</summary>
        internal static List<(string space, string name)> TypesIn(string code)
        {
            string text = Remarks.Replace(code, " ");
            string space = Regex.Match(text, @"\bnamespace\s+([\w.]+)").Groups[1].Value;
            return Regex.Matches(text, @"\b(?:class|struct|interface|enum|record)\s+([A-Za-z_]\w*)").Cast<Match>().Select(m => (space, m.Groups[1].Value)).Distinct().ToList();
        }

        /// <summary>
        /// Brings what <see cref="Read"/> checked into <i>My models</i> as a model of the person's own, under <see cref="Incoming.OpensAs"/> or the first
        /// free numbered one (<see cref="FreeName"/>), and opens it with <paramref name="open"/>. When something
        /// fails, nothing of it stays. The caller has asked about its code and dealt with unsaved changes.
        /// </summary>
        public static SimuLeanModels.Model Bring(Incoming incoming, bool open = true)
        {
            string models = SimuLeanModels.ModelsFolder, name = FreeName(incoming);
            if (TooLong(incoming, name) is string far) throw new InvalidDataException($"'{Path.GetFileName(incoming.File)}' was not opened: {far}.");
            string folder = models + "/" + SimuLeanModels.CheckNewName(name);
            string staged = incoming.Staging + "/model";
            MakeReady(incoming, staged, folder, name);
            bool newRoot = !Directory.Exists(Full(models));   // (the disk: Unity may not have seen it yet)
            var written = new List<string>();
            bool came = false;
            try
            {
                SimuLeanModels.EnsureFolder(models);
                if (Directory.Exists(Full(folder))) throw new IOException($"There is already a folder {folder}.");
                came = true;
                PackArchive.MoveFolder(staged, Full(folder));
                foreach (string rule in incoming.Rules)
                {
                    string stem = RulesFolder + "/" + Path.GetFileNameWithoutExtension(rule), to = stem + ".cs";
                    for (int i = 2; File.Exists(Full(to)); i++) to = $"{stem}_{i}.cs";
                    Directory.CreateDirectory(Full(RulesFolder));
                    File.Copy(rule, Full(to));
                    written.Add(to);
                }
                AssetDatabase.Refresh();
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>($"{folder}/{name}.unity") == null) throw new IOException("Unity could not read its scene.");
                foreach (string file in incoming.Unread.Select(p => folder + "/" + p))
                    if (IsUnitysOwn(file) && ModelReach.ProblemOfBinary(file) is string why)
                        throw new InvalidDataException($"'{Path.GetFileName(incoming.File)}' was not opened: {why}.");
                SimuLeanModels.Arrived(folder, incoming.Name, name, incoming.Author, incoming.OpensAs != incoming.Name);
                var model = SimuLeanModels.Get(name);
                if (open) EditorSceneManager.OpenScene(model.ScenePath, OpenSceneMode.Single);
                return SimuLeanModels.Get(name);
            }
            catch
            {
                foreach (string rule in written) Remove(rule);
                if (came) Remove(folder);
                if (newRoot) RemoveEmpty(models);
                AssetDatabase.Refresh();
                throw;
            }
        }

        private static void Remove(string path)
        {
            if (AssetDatabase.DeleteAsset(path)) return;
            if (Directory.Exists(Full(path))) PackArchive.Patiently(() => Directory.Delete(Full(path), true));
            if (File.Exists(Full(path))) File.Delete(Full(path));
            if (File.Exists(Full(path) + ".meta")) File.Delete(Full(path) + ".meta");
        }

        // an asset in the form that Unity itself keeps, not one that it converts from a picture or a 3D model
        private static bool IsUnitysOwn(string path)
            => AssetImporter.GetAtPath(path) is AssetImporter by && (by.GetType() == typeof(AssetImporter) || by.GetType().Name == "NativeFormatImporter");

        // the folder of the models, when this opening made it: nothing goes with it
        private static void RemoveEmpty(string folder)
        {
            if (!Directory.Exists(Full(folder)) || Directory.EnumerateFileSystemEntries(Full(folder)).Any()) return;
            Directory.Delete(Full(folder), false);
            if (File.Exists(Full(folder) + ".meta")) File.Delete(Full(folder) + ".meta");
        }

        private static readonly Regex MetaGuid = new Regex(@"(?m)^guid: ([0-9a-f]{32})\s*$");
        private static readonly Regex AnyGuid = new Regex(@"(?<![0-9a-zA-Z])[0-9a-f]{32}(?![0-9a-zA-Z])");

        /// <summary>In the staging folder: new GUIDs, the paths of the new folder, and the scene and its layouts under the new name.</summary>
        private static void MakeReady(Incoming incoming, string staged, string folder, string name)
        {
            var guids = new Dictionary<string, string>();
            foreach (string meta in Directory.GetFiles(staged, "*.meta", SearchOption.AllDirectories))
            {
                var m = MetaGuid.Match(File.ReadAllText(meta));
                if (!m.Success) continue;
                string of = WithoutMeta(meta);
                guids[m.Groups[1].Value] = incoming.Had.TryGetValue(incoming.Had.Keys.FirstOrDefault(k => Path.GetFullPath(k) == Path.GetFullPath(of)) ?? "", out string here) && here.Length > 0
                    ? here : Guid.NewGuid().ToString("N");
            }
            foreach (string file in incoming.Had.Keys) { File.Delete(file); File.Delete(file + ".meta"); }

            var moved = new[] { (incoming.Folder, folder) };
            foreach (string file in Directory.GetFiles(staged, "*", SearchOption.AllDirectories))
            {
                string rel = file.Substring(staged.Length + 1).Replace('\\', '/');
                bool names = IsNamingText(file, rel);
                if (!names && !HasExtension(rel, ".meta") && !IsText(file)) continue;
                // byte for letter, so that what is not a GUID stays as it was, in whatever encoding
                string text = Latin.GetString(File.ReadAllBytes(file));
                string now = AnyGuid.Replace(text, m => guids.TryGetValue(m.Value, out string g) ? g : m.Value);
                if (names)
                {
                    string read = Encoding.UTF8.GetString(Latin.GetBytes(now)), put = PathsInText.Repoint(read, moved);
                    if (put != read) now = Latin.GetString(Encoding.UTF8.GetBytes(put));
                }
                if (now != text) File.WriteAllBytes(file, Latin.GetBytes(now));
            }

            if (name == incoming.Name) return;
            File.Move($"{staged}/{incoming.Name}.unity", $"{staged}/{name}.unity");
            if (File.Exists($"{staged}/{incoming.Name}.unity.meta")) File.Move($"{staged}/{incoming.Name}.unity.meta", $"{staged}/{name}.unity.meta");
            string layouts = $"{staged}/{LayoutFiles.Folder}/{incoming.Name}", ownLayouts = $"{staged}/{LayoutFiles.Folder}/{name}";
            if (!Directory.Exists(layouts)) return;
            Directory.Move(layouts, ownLayouts);
            if (File.Exists(layouts + ".meta")) File.Move(layouts + ".meta", ownLayouts + ".meta");
        }

        // ── helpers ──────────────────────────────────────────────────────────

        private static readonly Encoding Latin = Encoding.GetEncoding(28591);

        // an asset serialised as text, or the file of a layout: what names files by their path
        private static bool IsNamingText(string file, string rel)
        {
            if (HasExtension(rel, ".json") && rel.StartsWith(LayoutFiles.Folder + "/", StringComparison.Ordinal)) return true;
            using (var reader = new StreamReader(file))
            {
                var head = new char[5];
                return reader.Read(head, 0, 5) == 5 && new string(head) == "%YAML";
            }
        }

        private static bool IsText(string file)
        {
            if (new FileInfo(file).Length > 64 * 1024 * 1024) return false;
            using (var s = File.OpenRead(file))
            {
                var head = new byte[4096];
                int n = s.Read(head, 0, head.Length);
                return Array.IndexOf(head, (byte)0, 0, n) < 0;
            }
        }

        /// <summary>Why a path from the model's folder is not one that every computer takes and that stays inside it; null when it is.</summary>
        private static string NotPlain(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Length > 240) return "the name of a file is empty or too long";
            string why = $"the name '{Printable(path)}' is not one that every computer takes";
            if (path.Any(c => c < 0x20 || c == 0x7f || "\\:*?\"<>|".IndexOf(c) >= 0)) return why;
            foreach (string part in path.Split('/'))
                if (part.Length == 0 || part.StartsWith(".") || part.EndsWith(".") || part.StartsWith(" ") || part.EndsWith(" ") || PackArchive.IsDevice(part)) return why;
            return null;
        }

        // C# is asked about, and Python only runs when a person registers it; a program that is already built, or what changes how
        // the project is compiled, is never taken
        private static bool IsRefusedCode(string path) => PackArchive.IsCode(path) && !HasExtension(path, ".cs") && !HasExtension(path, ".py") || Array.IndexOf(Opened, Path.GetExtension(path).ToLowerInvariant()) >= 0;

        // the system runs what is in them when they are opened with a double click
        private static readonly string[] Opened = { ".lnk", ".url", ".hta", ".scr", ".pif", ".jse", ".vbe", ".wsf", ".msc", ".reg", ".command", ".desktop", ".unitypackage" };

        private static bool HasExtension(string path, string extension) => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
        private static string WithoutMeta(string path) => HasExtension(path, ".meta") ? path.Substring(0, path.Length - 5) : path;
        private static string Printable(string s) => OneLine(s, 120);
        private static string OneLine(string s, int most)
        {
            s = new string((s ?? "").Select(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format ? ' ' : c).ToArray()).Trim();
            return s.Length <= most ? s : s.Substring(0, most) + "…";
        }

        private static string Hash(byte[] bytes) { using (var sha = SHA256.Create()) return Hex(sha.ComputeHash(bytes)); }
        private static string Hash(string file) { using (var sha = SHA256.Create()) using (var s = File.OpenRead(file)) return Hex(sha.ComputeHash(s)); }
        private static string Hex(byte[] bytes) => string.Concat(bytes.Select(b => b.ToString("x2")));

        private static string Full(string path) => Path.Combine(ResultsOutput.ProjectRoot, path).Replace('\\', '/');
    }
}
