using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using SimuLeanVersion = SimuLean.Serialization.SimuLeanVersion;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Model management: the project's models and the examples, shared by the SimuLean window's Models tab and
    /// the <c>simulean_models</c> / <c>simulean_card</c> commands, so people and agents get the same behaviour.
    /// <para>A <b>model</b> is a folder <c>&lt;modelsFolder&gt;/&lt;Name&gt;/</c> (project setting
    /// <see cref="SimuLeanProjectSettings.modelsFolder"/>, default <c>Assets/SimuLeanModels</c>) holding its scene
    /// <c>&lt;Name&gt;.unity</c>, its card (<see cref="SimuLeanModelCard"/>, <c>ModelCard.asset</c>), its thumbnail
    /// (<c>Thumbnail.png</c>, captured when the scene is saved) and its own data; its exported results go to
    /// <c>&lt;resultsFolder&gt;/&lt;Name&gt;/</c> (<see cref="ResultsOutput.Folder(string, string)"/>).</para>
    /// <para>An <b>example</b> is a scene under <c>Assets/Scenes</c> (not the neutral scene) or under an installed content
    /// pack's <c>Scenes/</c> folder (<see cref="ExampleFolders"/>). It is never opened itself:
    /// <see cref="CopyExample"/> copies it — with the assets of its own folders (<c>&lt;Example&gt;/</c>,
    /// <c>&lt;Example&gt;_*/</c> beside it), references remapped to the copies — into a new model whose card names it
    /// (<c>copiedFrom</c>).</para>
    /// Nothing here prompts: the callers check for unsaved scenes first (the window with Unity's save prompt, the commands
    /// by refusing).
    /// </summary>
    [InitializeOnLoad]
    public static class SimuLeanModels
    {
        public const string ExamplesFolder = "Assets/Scenes";

        /// <summary>The scenes that only the tests use: no list shows them.</summary>
        public const string TestScenesFolder = "Assets/SimuLean.Unity/Editor/Tests/Scenes";

        /// <summary>The folders whose scenes are examples: the core's <see cref="ExamplesFolder"/> and the <c>Scenes/</c>
        /// folder of every content pack in the project (<c>Assets/SimuLean.Packs/&lt;Pack&gt;/Scenes</c>).</summary>
        public static string[] ExampleFolders()
        {
            var folders = new List<string> { ExamplesFolder };
            if (Directory.Exists(LibraryModels.PacksRoot))
                folders.AddRange(Directory.GetDirectories(LibraryModels.PacksRoot).Select(d => d.Replace('\\', '/') + "/Scenes")
                    .Where(AssetDatabase.IsValidFolder).OrderBy(d => d, StringComparer.Ordinal));
            return folders.ToArray();
        }

        // an example's category: its folder under Assets/Scenes (none = "Basics"); in a pack, the pack's
        // kind ("Showcases", a sector pack's scenes under "Packs") and then its folder under the pack's Scenes ("Tests")
        private static string CategoryOf(string dir)
        {
            if (dir.StartsWith(LibraryModels.PacksRoot, StringComparison.Ordinal))
            {
                string[] parts = dir.Substring(LibraryModels.PacksRoot.Length).Split('/');      // <Pack>/Scenes[/sub…]
                string sub = string.Join(" ", parts.Skip(2));
                return sub.Length > 0 ? Humanise(sub) : parts[0] == "Showcases" ? "Showcases" : "Packs";
            }
            return dir == ExamplesFolder ? "Basics" : Humanise(dir.Substring(ExamplesFolder.Length + 1).Replace('/', ' '));
        }
        public const int ThumbnailWidth = 320, ThumbnailHeight = 180;

        /// <summary>Tests only: another models folder (under Assets), so test runs never touch the project's models or its settings.</summary>
        public static string ModelsFolderOverride { get; set; }

        static SimuLeanModels()
        {
            if (Application.isBatchMode) return;
            EditorSceneManager.sceneSaved -= OnSceneSaved;
            EditorSceneManager.sceneSaved += OnSceneSaved;
        }

        // ── what there is ────────────────────────────────────────────────────

        /// <summary>One of the project's models.</summary>
        public sealed class Model
        {
            public string Name, Folder, ScenePath;
            public SimuLeanModelCard Card;
            public DateTime Modified;
            public string DisplayName => Card != null && !string.IsNullOrWhiteSpace(Card.displayName) ? Card.displayName : Name;
            public string Description => Card != null ? Card.description ?? "" : "";
            public string CopiedFrom => Card != null ? Card.copiedFrom ?? "" : "";
            /// <summary>Made in a tutorial, followed or seen finished: not work of the person's own.</summary>
            public bool FromTutorial => Card != null && !string.IsNullOrEmpty(Card.tutorial);
            public string ThumbnailPath => Folder + "/" + SimuLeanModelCard.ThumbnailName;
            public string CardPath => Folder + "/" + SimuLeanModelCard.FileName;
        }

        /// <summary>One example scene of the repository, with its card when it has one (<see cref="ExampleCardPath"/>).</summary>
        public sealed class Example
        {
            public string Name, ScenePath, Category;
            public SimuLeanModelCard Card;
            /// <summary>False for an example of a pack that is not installed: named by the classification, no scene yet.</summary>
            public bool InProject = true;
            /// <summary>The packs it takes models from that are not installed (its own first): what opening it lacks.</summary>
            public List<string> MissingPacks = new List<string>();
            public string DisplayName => Card != null && !string.IsNullOrWhiteSpace(Card.displayName) ? Card.displayName : InProject ? Name : Name.Replace('_', ' ');
            public string Description => Card != null ? Card.description ?? "" : "";
            public string CardPath => ExampleCardPath(ScenePath);

            private string field;
            /// <summary>The pack it is an example of: its own, or for a showcase the first of those it takes its models from.
            /// The core when it takes none.</summary>
            public string Field => field ??= FieldOf(ScenePath);
        }

        /// <summary>The models folder (an asset path under <c>Assets</c>).</summary>
        public static string ModelsFolder
        {
            get
            {
                string f = (ModelsFolderOverride ?? SimuLeanProjectSettings.Load().modelsFolder ?? "").Trim().Replace('\\', '/').TrimEnd('/');
                if (string.IsNullOrEmpty(f)) f = SimuLeanProjectSettings.DefaultModelsFolder;
                if (!f.StartsWith("Assets/", StringComparison.Ordinal))
                    throw new InvalidOperationException($"The models folder '{f}' is not a folder under Assets: set one such as " +
                                                        $"'{SimuLeanProjectSettings.DefaultModelsFolder}' (SimuLean window ▸ Settings ▸ Models).");
                return f;
            }
        }

        /// <summary>The project's models, recently modified first.</summary>
        public static List<Model> List()
        {
            var list = new List<Model>();
            string root = ModelsFolder;
            if (!AssetDatabase.IsValidFolder(root)) return list;
            foreach (string folder in AssetDatabase.GetSubFolders(root))
            {
                var m = ModelAt(folder);
                if (m != null) list.Add(m);
            }
            return list.OrderByDescending(m => m.Modified).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The model of <paramref name="folder"/> (one holding <c>&lt;its name&gt;.unity</c>), else null.</summary>
        public static Model ModelAt(string folder)
        {
            folder = folder.Replace('\\', '/').TrimEnd('/');
            string name = folder.Substring(folder.LastIndexOf('/') + 1);
            string scene = folder + "/" + name + ".unity";
            if (!File.Exists(Full(scene))) return null;
            var card = AssetDatabase.LoadAssetAtPath<SimuLeanModelCard>(folder + "/" + SimuLeanModelCard.FileName);
            var modified = card != null ? card.ModifiedTime : DateTime.MinValue;
            if (modified == DateTime.MinValue) modified = File.GetLastWriteTime(Full(scene));
            return new Model { Name = name, Folder = folder, ScenePath = scene, Card = card, Modified = modified };
        }

        /// <summary>The model named <paramref name="name"/> (folder name or display name, any case), else null.</summary>
        public static Model Find(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            name = name.Trim();
            var all = List();
            return all.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase))
                   ?? all.FirstOrDefault(m => string.Equals(m.DisplayName, name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The model named <paramref name="name"/>, or an error listing the models.</summary>
        public static Model Get(string name)
            => Find(name) ?? throw new ArgumentException($"No model '{name}' in {ModelsFolder} (models: " +
                                                         $"{(List().Count == 0 ? "none" : string.Join(", ", List().Select(m => m.Name)))}).");

        /// <summary>The model whose scene is <paramref name="scenePath"/>, else null.</summary>
        public static Model ModelOfScene(string scenePath)
        {
            if (string.IsNullOrEmpty(scenePath)) return null;
            var m = ModelAt(Path.GetDirectoryName(scenePath).Replace('\\', '/'));
            return m != null && m.ScenePath == scenePath ? m : null;
        }

        /// <summary>The card of the scene <paramref name="scenePath"/>: a model's (its folder's <c>ModelCard.asset</c>), else an
        /// example's (<see cref="ExampleCardPath"/>), else null.</summary>
        public static SimuLeanModelCard CardOf(string scenePath)
            => string.IsNullOrEmpty(scenePath) ? null
               : ModelCardOf(scenePath) ?? AssetDatabase.LoadAssetAtPath<SimuLeanModelCard>(ExampleCardPath(scenePath));

        /// <summary>The card of an example scene: <c>ModelCard.asset</c> in the example's own folder
        /// <c>&lt;Example&gt;/</c> beside its scene — examples share their folder, so the card cannot sit beside the scene. A
        /// copy of the example takes its card's text (<see cref="CopyExample"/>).</summary>
        public static string ExampleCardPath(string scenePath)
            => Path.GetDirectoryName(scenePath).Replace('\\', '/') + "/" + Path.GetFileNameWithoutExtension(scenePath) + "/" + SimuLeanModelCard.FileName;

        // A model's own card, beside its scene (the save hook and the thumbnail look only here: saving an example scene
        // leaves its folder and card alone).
        internal static SimuLeanModelCard ModelCardOf(string scenePath)
            => string.IsNullOrEmpty(scenePath) ? null
               : AssetDatabase.LoadAssetAtPath<SimuLeanModelCard>(Path.GetDirectoryName(scenePath).Replace('\\', '/') + "/" + SimuLeanModelCard.FileName);

        /// <summary>The packs a scene takes models from that are not installed; for a model copied from an example, give the
        /// example's path (<see cref="Model.CopiedFrom"/>).</summary>
        public static List<string> MissingPacksOf(string examplePath)
            => PackContents.PacksOfScene(examplePath).Where(p => !LibraryModels.IsInstalled(p)).ToList();

        // the showcases made only of the core's models, which their packs do not tell
        private static readonly string[] WarehouseShowcases = { "AMR_Warehouse", "Fulfilment_Centre" };

        internal static string FieldOf(string examplePath)
        {
            var packs = PackContents.PacksOfScene(examplePath);
            return packs.FirstOrDefault(p => p != SimuLeanPacks.Showcases)
                   ?? (WarehouseShowcases.Contains(Path.GetFileNameWithoutExtension(examplePath)) ? SimuLeanPacks.Intralogistics : SimuLeanPacks.Core);
        }

        /// <summary>The examples in the project and those of the packs that are not installed, in the order of <see cref="Examples"/>.</summary>
        public static List<Example> ExamplesWithNotInstalled()
        {
            var here = Examples();
            var others = PackContents.Read().assets
                .Where(a => a.path != null && a.path.EndsWith(".unity", StringComparison.Ordinal) && !LibraryModels.IsInstalled(a.pack)
                            && here.All(e => e.ScenePath != a.path))
                .Select(a => new Example
                {
                    Name = Path.GetFileNameWithoutExtension(a.path), ScenePath = a.path, InProject = false, MissingPacks = MissingPacksOf(a.path),
                    Category = CategoryOf(Path.GetDirectoryName(a.path).Replace('\\', '/')),
                });
            return InOrder(here.Concat(others));
        }

        /// <summary>The example scenes in the project (under <see cref="ExampleFolders"/>, the neutral scene left out), by
        /// category then name; those of the packs by pack before the name.</summary>
        public static List<Example> Examples()
        {
            var list = new List<Example>();
            foreach (string guid in AssetDatabase.FindAssets("t:Scene", ExampleFolders()))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (path == SimuLeanTestRunner.NeutralScene || !path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)) continue;
                string dir = Path.GetDirectoryName(path).Replace('\\', '/');
                string category = CategoryOf(dir);
                list.Add(new Example { Name = Path.GetFileNameWithoutExtension(path), ScenePath = path, Category = category,
                                       MissingPacks = MissingPacksOf(path),
                                       Card = AssetDatabase.LoadAssetAtPath<SimuLeanModelCard>(ExampleCardPath(path)) });
            }
            return InOrder(list);
        }

        // a pack's examples stay together: a person looks for those of their field, and a lecturer for the practicals
        private static List<Example> InOrder(IEnumerable<Example> examples)
            => examples.OrderBy(e => CategoryRank(e.Category)).ThenBy(e => e.Category).ThenBy(e => e.Category == "Packs" ? e.Field : "").ThenBy(e => e.Name).ToList();

        /// <summary>The models copied from the example <paramref name="examplePath"/>, recent first.</summary>
        public static List<Model> CopiesOf(string examplePath) => List().Where(m => m.CopiedFrom == examplePath).ToList();

        // ── names ────────────────────────────────────────────────────────────

        private static readonly Regex NamePattern = new Regex(@"^[A-Za-z0-9][A-Za-z0-9 _\-]*$");

        /// <summary>Whether a model can have that name.</summary>
        internal static bool IsName(string name) => name != null && name.Length <= 64 && name == name.Trim() && NamePattern.IsMatch(name);

        /// <summary>Checks <paramref name="name"/> as a new model's name (letters, digits, spaces, _ and -; not taken);
        /// returns it trimmed.</summary>
        public static string CheckNewName(string name, Model renaming = null)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) throw new ArgumentException("A model needs a name.");
            if (name.Length > 64) throw new ArgumentException($"'{name}' is too long (at most 64 characters).");
            if (!NamePattern.IsMatch(name))
                throw new ArgumentException($"'{name}' is not a valid model name: use letters, digits, spaces, '_' and '-', starting with a letter or digit.");
            // A folder of that name is taken when it holds a model; a folder without one (data put there first) is used by a
            // new model as it is. A rename moves the folder, so any folder of that name is taken for it.
            string existing = Directory.Exists(Full(ModelsFolder))
                ? Directory.GetDirectories(Full(ModelsFolder)).Select(Path.GetFileName)
                           .FirstOrDefault(f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase))
                : null;
            if (existing == null) return name;
            string existingFolder = ModelsFolder + "/" + existing;
            if (renaming != null)
            {
                if (existingFolder != renaming.Folder)
                    throw new ArgumentException($"There is already a folder '{existing}' (a free name: '{FreeName(name)}').");
                return name;
            }
            if (HoldsModel(existingFolder))
                throw new ArgumentException($"There is already a model '{existing}' (a free name: '{FreeName(name)}').");
            if (!string.Equals(existing, name, StringComparison.Ordinal))
                throw new ArgumentException($"There is a folder '{existing}' in {ModelsFolder} that differs from '{name}' only in case: use '{existing}' or another name.");
            return name;
        }

        /// <summary><paramref name="baseName"/> if no model has it, else the first free numbered name (<c>Name_2</c>, <c>Name_3</c>…).</summary>
        public static string FreeName(string baseName)
        {
            baseName = Regex.Replace((baseName ?? "").Trim(), @"[^A-Za-z0-9 _\-]", "_");
            if (baseName.Length == 0) baseName = "Model";
            var taken = new HashSet<string>(AssetDatabase.IsValidFolder(ModelsFolder)
                ? AssetDatabase.GetSubFolders(ModelsFolder).Select(f => f.Substring(f.LastIndexOf('/') + 1)) : Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
            if (!taken.Contains(baseName)) return baseName;
            for (int i = 2; ; i++)
                if (!taken.Contains($"{baseName}_{i}")) return $"{baseName}_{i}";
        }

        // ── create / copy / rename / delete ──────────────────────────────────

        /// <summary>
        /// A new model: its folder, a scene set up as a new scene is (<see cref="SimuLeanSceneSetup.SetUpScene"/>: the clock with
        /// its views, the camera, the floor) saved as <c>&lt;Name&gt;.unity</c>, and its card. With <paramref name="open"/> the
        /// scene replaces the open ones (the caller has dealt with unsaved changes); without, it is made beside them and
        /// closed (needs no untitled scene open).
        /// </summary>
        /// <param name="configure">Applied to the new scene after its set-up and before it is saved (the clock's time unit
        /// and horizon of <c>simulean_models action=new</c>).</param>
        /// <param name="tutorial">The tutorial it is made in, if any.</param>
        public static Model Create(string name, bool open = true, string description = "", Action<Scene> configure = null, string tutorial = "")
        {
            name = CheckNewName(name);
            if (!open && AnyUntitledScene())
                throw new InvalidOperationException("An untitled scene is open: save it first (a new scene cannot be made beside it).");
            string folder = MakeModelFolder(name);
            string scenePath = folder + "/" + name + ".unity";
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, open ? NewSceneMode.Single : NewSceneMode.Additive);
            try
            {
                SimuLeanSceneSetup.SetUpScene(scene);
                configure?.Invoke(scene);
                if (!EditorSceneManager.SaveScene(scene, scenePath))
                    throw new InvalidOperationException($"The scene of '{name}' could not be saved to {scenePath}.");
                var card = NewCard(folder, name, scenePath, "", description, SimuLeanVersion.Current);
                if (!string.IsNullOrEmpty(tutorial)) { card.tutorial = tutorial; SaveCard(card); }
                if (open) CaptureThumbnailLater(scenePath);
            }
            finally
            {
                if (!open && scene.IsValid()) EditorSceneManager.CloseScene(scene, true);
            }
            return ModelAt(folder);
        }

        /// <summary>
        /// A copy of the example <paramref name="examplePath"/> as a new model (<paramref name="name"/>, by default the
        /// example's name or the first free numbered one): the scene and the assets of the example's own folders
        /// (<c>&lt;Example&gt;/</c>, <c>&lt;Example&gt;_*/</c> beside it), the copies' references to each other remapped, and
        /// a card whose <c>copiedFrom</c> is the example. Opened with <paramref name="open"/>.
        /// </summary>
        public static Model CopyExample(string examplePath, string name = null, bool open = true)
            => CopyExample(examplePath, name, open, out _);

        /// <summary><see cref="CopyExample(string, string, bool)"/>; <paramref name="ownAssets"/> = the example's own assets
        /// (of its folders) the copied scene now references as copies with new GUIDs: the copy is self-contained, so its
        /// scene can never be written back over the example (it would point at assets the example does not have) — an
        /// example is edited in place by its maintainer (<c>simulean_models action=open example=… maintain=true</c>).</summary>
        public static Model CopyExample(string examplePath, string name, bool open, out List<string> ownAssets)
        {
            if (string.IsNullOrEmpty(examplePath) || !examplePath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase) || !File.Exists(Full(examplePath)))
                throw new ArgumentException($"'{examplePath}' is not a scene of the project.");
            string exName = Path.GetFileNameWithoutExtension(examplePath);
            name = CheckNewName(string.IsNullOrWhiteSpace(name) ? FreeName(exName) : name);
            string folder = MakeModelFolder(name);
            string scenePath = folder + "/" + name + ".unity";
            var pairs = new List<(string from, string to)> { (examplePath, scenePath) };
            var folders = new List<(string from, string to)>();
            if (!AssetDatabase.CopyAsset(examplePath, scenePath)) throw new InvalidOperationException($"{examplePath} could not be copied to {scenePath}.");
            string dir = Path.GetDirectoryName(examplePath).Replace('\\', '/');
            foreach (string own in AssetDatabase.GetSubFolders(dir))
            {
                string sub = own.Substring(own.LastIndexOf('/') + 1);
                if (sub != exName && !sub.StartsWith(exName + "_", StringComparison.Ordinal)) continue;
                string target = folder + "/" + sub;
                if (!AssetDatabase.CopyAsset(own, target)) throw new InvalidOperationException($"{own} could not be copied to {target}.");
                pairs.AddRange(FilesIn(own).Select(f => (f, target + f.Substring(own.Length))));
                folders.Add((own, target));
            }
            LayoutFiles.CopyTo(examplePath, scenePath);
            string layouts = LayoutFiles.FolderOf(examplePath), ownLayouts = LayoutFiles.FolderOf(scenePath);
            if (AssetDatabase.IsValidFolder(layouts)) pairs.AddRange(FilesIn(layouts).Select(f => (f, ownLayouts + f.Substring(layouts.Length))));
            RemapReferences(pairs, folders);
            // the example's assets the copied scene now points at through their copies
            string sceneText = File.Exists(Full(scenePath)) ? File.ReadAllText(Full(scenePath)) : "";
            ownAssets = pairs.Skip(1).Where(x => !x.to.EndsWith("/" + SimuLeanModelCard.FileName, StringComparison.Ordinal))
                             .Where(x => AssetDatabase.AssetPathToGUID(x.to) is string g && g.Length > 0 && sceneText.Contains("guid: " + g) || PathsInText.Names(sceneText, x.to))
                             .Select(x => x.from).ToList();
            // the example's card (in its own folder, copied with it) becomes the model's card, beside the scene
            var exampleCard = AssetDatabase.LoadAssetAtPath<SimuLeanModelCard>(ExampleCardPath(examplePath));
            string copiedDir = folder + "/" + exName, copiedCard = copiedDir + "/" + SimuLeanModelCard.FileName;
            if (AssetDatabase.LoadAssetAtPath<SimuLeanModelCard>(copiedCard) != null)
            {
                AssetDatabase.DeleteAsset(copiedCard);
                // the templates kept beside the example's card stay beside it
                if (AssetDatabase.IsValidFolder(copiedDir + "/" + TemplateRecords.Folder))
                    AssetDatabase.MoveAsset(copiedDir + "/" + TemplateRecords.Folder, folder + "/" + TemplateRecords.Folder);
                if (FilesIn(copiedDir).Count == 0 && AssetDatabase.GetSubFolders(copiedDir).Length == 0) AssetDatabase.DeleteAsset(copiedDir);
            }
            var card = NewCard(folder, name, scenePath, examplePath, $"A copy of the example {exName}.", SimuLeanVersion.Current);
            if (exampleCard != null)
            {
                foreach (string f in new[] { "description", "represents", "kpis", "parameters", "assumptions" })
                    card.Set(f, PathsInText.Repoint(exampleCard.Get(f), folders));   // a card says which table to edit
                SaveCard(card);
            }
            if (open)
            {
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                CaptureThumbnailLater(scenePath);
            }
            return ModelAt(folder);
        }

        /// <summary>A copy of the model <paramref name="source"/> named <paramref name="name"/> (default: the first free
        /// numbered name): its whole folder, the scene renamed, references inside it remapped to the copies, a new card date.</summary>
        public static Model Duplicate(Model source, string name = null, bool open = false)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            name = CheckNewName(string.IsNullOrWhiteSpace(name) ? FreeName(source.Name) : name);
            EnsureFolder(ModelsFolder);
            string folder = ModelsFolder + "/" + name;
            if (!AssetDatabase.CopyAsset(source.Folder, folder)) throw new InvalidOperationException($"{source.Folder} could not be copied to {folder}.");
            RemapReferences(FilesIn(source.Folder).Select(f => (f, folder + f.Substring(source.Folder.Length))).ToList(), new[] { (source.Folder, folder) });
            string copiedScene = folder + "/" + source.Name + ".unity", scenePath = folder + "/" + name + ".unity";
            string error = AssetDatabase.RenameAsset(copiedScene, name);
            if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException($"The copied scene could not be renamed: {error}");
            LayoutFiles.SceneRenamed(folder, source.Name, name);
            var card = AssetDatabase.LoadAssetAtPath<SimuLeanModelCard>(folder + "/" + SimuLeanModelCard.FileName);
            if (card == null) NewCard(folder, name, scenePath, source.CopiedFrom, source.Description);
            else
            {
                string now = DateTime.Now.ToString(SimuLeanModelCard.DateFormat);
                card.displayName = name;
                card.scenePath = scenePath;
                card.tutorial = "";
                card.created = now;
                card.modified = now;
                SaveCard(card);
            }
            if (open) EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            return ModelAt(folder);
        }

        /// <summary>The card of a model that came from a file (<see cref="ModelFile"/>): it keeps its author and what is written on it, and is
        /// from now on that of a model of the person's own, dated today so that it is the first of the list.</summary>
        internal static void Arrived(string folder, string sentAs, string name, string author, bool ofTheFile)
        {
            string scenePath = folder + "/" + name + ".unity";
            var card = AssetDatabase.LoadAssetAtPath<SimuLeanModelCard>(folder + "/" + SimuLeanModelCard.FileName);
            if (card == null) (card = NewCard(folder, name, scenePath, "", "")).author = author ?? "";
            // two of the same title could not be told apart
            else if (name != sentAs)
                card.displayName = ofTheFile || string.IsNullOrWhiteSpace(card.displayName) || card.displayName == sentAs || !name.StartsWith(sentAs, StringComparison.Ordinal)
                    ? name : card.displayName + name.Substring(sentAs.Length);
            card.scenePath = scenePath;
            card.tutorial = "";
            card.modified = DateTime.Now.ToString(SimuLeanModelCard.DateFormat);
            SaveCard(card);
        }

        /// <summary>Renames <paramref name="model"/> (its folder, its scene, its card's name when it was the model's name).
        /// Its scene may be open, not with unsaved changes.</summary>
        public static Model Rename(Model model, string name)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            name = CheckNewName(name, model);
            if (name == model.Name) return model;
            var open = SceneManager.GetSceneByPath(model.ScenePath);
            if (open.IsValid() && open.isDirty) throw new InvalidOperationException($"'{model.Name}' has unsaved changes: save it first.");
            bool readsOwn = PathsInText.Names(File.ReadAllText(Full(model.ScenePath)), model.Folder, AssetDatabase.GetSubFolders(ModelsFolder));
            // its scene cannot be saved while it shows a layout, and it has to be, with the new paths
            if (readsOwn && open.IsValid() && open.isLoaded && LayoutReplay.ProtectedScene == model.ScenePath)
                throw new InvalidOperationException($"'{model.Name}' shows a layout, and its scene names files of its own folder, whose paths change with the name: go back to the base first.");
            string error = AssetDatabase.RenameAsset(model.ScenePath, name);
            if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException($"The scene could not be renamed: {error}");
            string folder = ModelsFolder + "/" + name;
            if (string.Equals(model.Name, name, StringComparison.OrdinalIgnoreCase))
            {   // a change of case only: through a temporary name (the file system ignores case)
                string temp = ModelsFolder + "/" + name + "__renaming";
                error = AssetDatabase.MoveAsset(model.Folder, temp);
                if (string.IsNullOrEmpty(error)) error = AssetDatabase.MoveAsset(temp, folder);
            }
            else error = AssetDatabase.MoveAsset(model.Folder, folder);
            if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException($"The folder could not be renamed: {error}");
            LayoutFiles.SceneRenamed(folder, model.Name, name);
            string scenePath = folder + "/" + name + ".unity";
            var moved = new[] { (model.Folder, folder) };
            // the file of an open scene is written by saving it: changed under it, Unity asks whether to read it again
            var shown = SceneManager.GetSceneByPath(scenePath);
            bool live = shown.IsValid() && shown.isLoaded;
            RemapPaths(FilesIn(folder).Where(f => !live || f != scenePath), moved);
            if (live && readsOwn)
            {
                RepointOpen(shown, moved);
                if (!EditorSceneManager.SaveScene(shown)) throw new InvalidOperationException($"'{name}' was renamed, but its scene could not be saved with the new paths of its files: save it.");
            }
            var card = AssetDatabase.LoadAssetAtPath<SimuLeanModelCard>(folder + "/" + SimuLeanModelCard.FileName);
            if (card != null)
            {
                if (string.IsNullOrWhiteSpace(card.displayName) || card.displayName == model.Name) card.displayName = name;
                card.scenePath = folder + "/" + name + ".unity";
                SaveCard(card);
            }
            return ModelAt(folder);
        }

        /// <summary>How a model's folder goes to the operating system's trash (a test replaces it, so that a test run sends nothing to
        /// the machine's); false: it could not be moved, and it stays.</summary>
        internal static Func<string, bool> MoveToTrash = AssetDatabase.MoveAssetToTrash;

        /// <summary>The other models that use a file of <paramref name="model"/> (by reference, by its path, or a class of its code).</summary>
        internal static List<string> UsersOf(Model model)
        {
            var guids = new HashSet<string>(FilesIn(model.Folder).Select(AssetDatabase.AssetPathToGUID));
            var guid = new Regex("[0-9a-f]{32}");
            string[] beside = AssetDatabase.GetSubFolders(ModelsFolder);
            var types = FilesIn(model.Folder).Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).SelectMany(f => ModelFile.TypesIn(File.ReadAllText(Full(f)))).Select(t => t.name).Distinct().ToList();
            bool Uses(string file)
            {
                if (types.Count > 0 && file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) return Regex.IsMatch(File.ReadAllText(Full(file)), @"\b(?:" + string.Join("|", types) + @")\b");
                if (!new[] { ".unity", ".prefab", ".asset", ".mat", ".json" }.Contains(Path.GetExtension(file).ToLowerInvariant())) return false;
                string text = File.ReadAllText(Full(file));
                return guid.Matches(text).Cast<Match>().Any(m => guids.Contains(m.Value)) || PathsInText.Names(text, model.Folder, beside);
            }
            return List().Where(m => m.Folder != model.Folder && FilesIn(m.Folder).Any(Uses)).Select(m => m.Name).ToList();
        }

        /// <summary>Moves <paramref name="model"/>'s folder to the operating system's trash (never a hard delete). Its scene
        /// must not be open.</summary>
        public static void Delete(Model model)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            if (SceneManager.GetSceneByPath(model.ScenePath).IsValid())
                throw new InvalidOperationException($"'{model.Name}' is open: open another scene first.");
            if (!MoveToTrash(model.Folder))
                throw new InvalidOperationException($"{model.Folder} could not be moved to the trash.");
        }

        /// <summary>Opens <paramref name="model"/>'s scene alone (the caller has dealt with unsaved changes).</summary>
        public static void Open(Model model)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            EditorSceneManager.OpenScene(model.ScenePath, OpenSceneMode.Single);
        }

        // ── the card ─────────────────────────────────────────────────────────

        /// <summary>The card fields <c>simulean_card</c> may set (the others are kept by SimuLean).</summary>
        public static readonly string[] WritableFields = { "displayName", "description", "author", "represents", "kpis", "parameters", "assumptions" };

        /// <summary>Sets a card field by name (<see cref="WritableFields"/>); saved at once.</summary>
        public static void SetCardField(SimuLeanModelCard card, string field, string value)
        {
            if (card == null) throw new ArgumentNullException(nameof(card));
            string f = WritableFields.FirstOrDefault(w => string.Equals(w, (field ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
            if (f == null)
            {
                bool known = SimuLeanModelCard.Fields.Any(x => string.Equals(x, (field ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
                throw new ArgumentException(known
                    ? $"field: '{field}' is kept by SimuLean (writable: {string.Join(", ", WritableFields)})."
                    : $"field: the card has no field '{field}' (writable: {string.Join(", ", WritableFields)}).");
            }
            Undo.RecordObject(card, "Model card " + f);
            card.Set(f, value);
            SaveCard(card);
        }

        // ── thumbnails and dates (on save) ───────────────────────────────────

        internal static void OnSceneSaved(Scene scene)
        {
            if (LayoutReplay.Copying) return;   // a copy was written, not the scene
            var card = ModelCardOf(scene.path);
            if (card == null)
            {
                // an example's card (beside its scene) follows the scene's path too; its date is the example's, not each save's
                FollowScene(CardOf(scene.path), scene.path);
                return;
            }
            card.modified = DateTime.Now.ToString(SimuLeanModelCard.DateFormat);
            card.savedWith = SimuLeanVersion.Current;
            if (card.scenePath != scene.path) card.scenePath = scene.path;
            SaveCard(card);
            CaptureThumbnailLater(scene.path);
        }

        /// <summary>Points <paramref name="card"/> at <paramref name="scenePath"/> when it names another path (saved; false when
        /// there is no card or nothing to change).</summary>
        public static bool FollowScene(SimuLeanModelCard card, string scenePath)
        {
            if (card == null || string.IsNullOrEmpty(scenePath) || card.scenePath == scenePath) return false;
            card.scenePath = scenePath;
            SaveCard(card);
            return true;
        }

        /// <summary>A scene moved or renamed: its card (a model's, an example's beside it — found at the new path, else the
        /// card that named the old one) names the new path.</summary>
        public static void SceneMoved(string from, string to)
        {
            var card = CardOf(to);
            if (card == null)
            {
                var old = CardOf(from);
                if (old != null && old.scenePath == from) card = old;
            }
            FollowScene(card, to);
        }

        /// <summary>After this editor tick: the thumbnail of the open model scene <paramref name="scenePath"/> (when it is still
        /// the active scene, out of Play).</summary>
        private static void CaptureThumbnailLater(string scenePath)
        {
            if (Application.isBatchMode) return;
            EditorApplication.delayCall += () =>
            {
                try
                {
                    var s = SceneManager.GetActiveScene();
                    if (s.path == scenePath && s.isLoaded && !EditorApplication.isPlayingOrWillChangePlaymode && ModelCardOf(scenePath) != null)
                        CaptureThumbnail(s);
                }
                catch (Exception e) { Debug.LogWarning($"[SimuLean] The model's thumbnail could not be captured: {e.Message}"); }
            };
        }

        /// <summary>Renders <c>Thumbnail.png</c> beside <paramref name="scene"/> (its model framed and drawn as
        /// <c>simulean_capture</c> does; the whole scene when it has no element). Returns its asset path, or null when there
        /// is nothing to frame.</summary>
        public static string CaptureThumbnail(Scene scene)
        {
            TeamMemberPreviews.EnsureAll();
            var content = ModelLayout.OfModel(scene);
            if (content.Elements == 0)
                content = ModelLayout.OfObjects(scene.GetRootGameObjects().Where(r => r.GetComponentInChildren<Renderer>() != null));
            if (content.IsEmpty) return null;
            string path = Path.GetDirectoryName(scene.path).Replace('\\', '/') + "/" + SimuLeanModelCard.ThumbnailName;
            var pose = SimuLeanCommands.Frame(content, 40f, 30f, 0f, 40f, (float)ThumbnailWidth / ThumbnailHeight);
            SimuLeanCommands.RenderPng(pose, 40f, ThumbnailWidth, ThumbnailHeight, Full(path),
                                       ModelLayout.Groups(SimuLeanCommands.DefaultConnections), content.Markers);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return path;
        }

        // ── helpers ──────────────────────────────────────────────────────────

        /// <summary>The new model's folder: created, or — when a folder of that name already exists without a model (files
        /// put there before the model, e.g. its data) — that folder, imported if Unity has not seen it yet.</summary>
        private static string MakeModelFolder(string name)
        {
            EnsureFolder(ModelsFolder);
            string folder = ModelsFolder + "/" + name;
            if (Directory.Exists(Full(folder)))
            {
                if (HoldsModel(folder)) throw new InvalidOperationException($"There is already a model in {folder}.");
                if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.ImportAsset(folder, ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceSynchronousImport);
                if (!AssetDatabase.IsValidFolder(folder)) throw new InvalidOperationException($"The folder {folder} exists but Unity could not import it.");
                return folder;
            }
            string made = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(ModelsFolder, name));
            if (made != folder)
            {
                // CreateFolder makes 'Name 1' when the name is in use in a way it does not report: never leave that behind
                if (!string.IsNullOrEmpty(made) && made != ModelsFolder) AssetDatabase.DeleteAsset(made);
                throw new InvalidOperationException($"The folder {folder} could not be created (Unity made '{made}' instead).");
            }
            return folder;
        }

        /// <summary>Whether <paramref name="folder"/> holds a model: a scene or a model card.</summary>
        private static bool HoldsModel(string folder)
            => Directory.Exists(Full(folder))
               && (Directory.GetFiles(Full(folder), "*.unity").Length > 0 || File.Exists(Full(folder + "/" + SimuLeanModelCard.FileName)));

        /// <summary>Creates the asset folder <paramref name="folder"/> (and its parents) when missing.</summary>
        public static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            // on the disk and not seen by Unity yet: CreateFolder would make 'Name 1' beside it
            if (Directory.Exists(Full(folder))) AssetDatabase.ImportAsset(folder, ImportAssetOptions.ForceSynchronousImport);
            if (AssetDatabase.IsValidFolder(folder)) return;
            string parent = folder.Substring(0, folder.LastIndexOf('/'));
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, folder.Substring(folder.LastIndexOf('/') + 1));
        }

        private static SimuLeanModelCard NewCard(string folder, string name, string scenePath, string copiedFrom, string description, string savedWith = "")
        {
            var card = ScriptableObject.CreateInstance<SimuLeanModelCard>();
            string now = DateTime.Now.ToString(SimuLeanModelCard.DateFormat);
            card.displayName = name;
            card.description = description ?? "";
            card.author = Author();
            card.scenePath = scenePath;
            card.copiedFrom = copiedFrom ?? "";
            card.created = now;
            card.modified = now;
            card.savedWith = savedWith;
            AssetDatabase.CreateAsset(card, folder + "/" + SimuLeanModelCard.FileName);
            AssetDatabase.SaveAssetIfDirty(card);
            return card;
        }

        private static void SaveCard(SimuLeanModelCard card)
        {
            EditorUtility.SetDirty(card);
            AssetDatabase.SaveAssetIfDirty(card);
        }

        private static string Author()
        {
            // (an account is named by its e-mail address: the card is shared with the model, so only the part before the @)
            string user = CloudProjectSettings.userName?.Split('@')[0];
            return string.IsNullOrWhiteSpace(user) || user == "anonymous" ? Environment.UserName : user;
        }

        private static bool AnyUntitledScene()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (string.IsNullOrEmpty(SceneManager.GetSceneAt(i).path)) return true;
            return false;
        }

        /// <summary>The asset files under <paramref name="folder"/> (subfolders included; no folders).</summary>
        private static List<string> FilesIn(string folder)
            => AssetDatabase.FindAssets("", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath).Distinct()
                            .Where(p => !AssetDatabase.IsValidFolder(p)).ToList();

        /// <summary>
        /// Makes the copies (<c>to</c>) reference each other instead of the originals (<c>from</c>): every GUID of an original
        /// is replaced by its copy's in the copies that are text assets (the project serialises as text), and every path inside
        /// the <paramref name="folders"/> copied (a table's file is named by its path) by the path of the copy.
        /// </summary>
        private static void RemapReferences(List<(string from, string to)> pairs, IReadOnlyCollection<(string from, string to)> folders)
        {
            RemapPaths(pairs.Select(p => p.to), folders);
            var map = new Dictionary<string, string>();
            foreach (var (from, to) in pairs)
            {
                string a = AssetDatabase.AssetPathToGUID(from), b = AssetDatabase.AssetPathToGUID(to);
                if (!string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && a != b) map[a] = b;
            }
            if (map.Count == 0) return;
            var guid = new Regex(@"(guid: )([0-9a-f]{32})");
            var inLayout = new Regex(@"(GlobalObjectId_V1-\d-)([0-9a-f]{32})");   // how a layout's file names an asset
            foreach (var (_, to) in pairs)
            {
                string file = Full(to);
                if (!File.Exists(file)) continue;
                if (!IsText(to, out bool layout)) continue;   // binary assets keep theirs
                string text = File.ReadAllText(file);
                string remapped = (layout ? inLayout : guid).Replace(text, m => map.TryGetValue(m.Groups[2].Value, out var b) ? m.Groups[1].Value + b : m.Value);
                if (remapped == text) continue;
                File.WriteAllText(file, remapped);
                AssetDatabase.ImportAsset(to, ImportAssetOptions.ForceUpdate);
            }
        }

        // an asset serialised as text, or the file of a layout
        private static bool IsText(string asset, out bool layout)
        {
            layout = asset.EndsWith(".json", StringComparison.Ordinal) && asset.Contains("/" + LayoutFiles.Folder + "/");
            if (layout) return true;
            using (var reader = new StreamReader(Full(asset)))
            {
                char[] head = new char[5];
                return reader.Read(head, 0, 5) == 5 && new string(head) == "%YAML";
            }
        }

        // the paths of the files of those folders, in the assets that name them
        private static void RemapPaths(IEnumerable<string> assets, IReadOnlyCollection<(string from, string to)> folders)
        {
            if (folders.Count == 0) return;
            foreach (string asset in assets.ToList())
            {
                if (!File.Exists(Full(asset)) || !IsText(asset, out _)) continue;
                string text = File.ReadAllText(Full(asset)), repointed = PathsInText.Repoint(text, folders);
                if (repointed == text) continue;
                File.WriteAllText(Full(asset), repointed);
                AssetDatabase.ImportAsset(asset, ImportAssetOptions.ForceUpdate);
            }
        }

        // the same in the objects of an open scene
        private static void RepointOpen(Scene scene, IReadOnlyCollection<(string from, string to)> folders)
        {
            foreach (var c in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MonoBehaviour>(true)).Where(c => c != null))
            {
                var o = new SerializedObject(c);
                bool changed = false;
                for (var p = o.GetIterator(); p.Next(true);)
                {
                    if (p.propertyType != SerializedPropertyType.String) continue;
                    string repointed = PathsInText.Repoint(p.stringValue, folders);
                    if (repointed == p.stringValue) continue;
                    p.stringValue = repointed;
                    changed = true;
                }
                if (changed) o.ApplyModifiedPropertiesWithoutUndo();
            }
            EditorSceneManager.MarkSceneDirty(scene);
        }

        private static string Full(string assetPath) => Path.Combine(ResultsOutput.ProjectRoot, assetPath);

        // the small ones first: those of the packs show one thing each, a showcase is a whole plant. Those of tests, last
        private static int CategoryRank(string category)
            => category == "Basics" ? 0 : category == "Packs" ? 1 : category == "Showcases" ? 2 : 3;

        private static string Humanise(string s) => Regex.Replace(s, "(?<=[a-z])(?=[A-Z])", " ");
    }
}
