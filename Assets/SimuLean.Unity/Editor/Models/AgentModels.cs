using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The models that <c>simulean_models</c> made in this editor session (new, duplicate, copy_example), the only ones it may
    /// delete, and only while everything in them is the commands' work. Each is known by the identity of its scene, not by its
    /// name, with the time and size of every file as the commands left it: a file that is new or different since is somebody
    /// else's. Work not saved is known by a tally of the objects that hold it (<see cref="Tally"/>), taken when a command ends
    /// and compared when the next one starts: a difference is somebody else's too, for good, also when a command saves it
    /// afterwards. Opening a model never makes it one of these. Kept across domain reloads, gone with the editor.
    /// </summary>
    [InitializeOnLoad]
    internal static class AgentModels
    {
        internal const string Key = "SimuLean.AgentMadeModels";

        // ── the list ─────────────────────────────────────────────────────────

        // the project and the process it belongs to: a list left by another one is no list
        private static string Owner
        {
            get { using (var p = Process.GetCurrentProcess()) return $"{ResultsOutput.ProjectRoot}|{p.Id}|{p.StartTime.Ticks.ToString(CultureInfo.InvariantCulture)}"; }
        }

        private static JObject Read()
        {
            string text = SessionState.GetString(Key, "");
            if (string.IsNullOrEmpty(text)) return new JObject();
            var list = JObject.Parse(text);
            return (string)list["owner"] == Owner && list["models"] is JObject models ? models : new JObject();
        }

        private static void Write(JObject models)
        {
            if (models.Count == 0) SessionState.EraseString(Key);
            else SessionState.SetString(Key, new JObject { ["owner"] = Owner, ["models"] = models }.ToString(Formatting.None));
        }

        /// <summary>Notes a model just made. <paramref name="there"/>: the files (<see cref="Look"/>) its folder had before, which are
        /// not the commands'.</summary>
        internal static void Made(SimuLeanModels.Model m, ICollection<string> there = null)
        {
            var models = Read();
            models[AssetDatabase.AssetPathToGUID(m.ScenePath)] = Entry(m, there);
            Write(models);
        }

        private static JObject Entry(SimuLeanModels.Model m, ICollection<string> notOurs)
        {
            var files = Look(m.Folder);
            foreach (string f in notOurs ?? new string[0]) files.Remove(f);
            return new JObject { ["scene"] = m.ScenePath, ["folder"] = AssetDatabase.AssetPathToGUID(m.Folder), ["files"] = JObject.FromObject(files) };
        }

        /// <summary>To be called before a rename by the commands; what it gives, after it, with the model as it is then.</summary>
        internal static Action<SimuLeanModels.Model> Renaming(SimuLeanModels.Model m)
        {
            string guid = AssetDatabase.AssetPathToGUID(m.ScenePath);
            if (!(Read()[guid] is JObject entry) || (string)entry["scene"] != m.ScenePath) return _ => { };
            var foreign = Foreign(entry, m.Folder);
            bool byHand = entry["byHand"] != null;
            return now =>
            {
                string Now(string file) => file == m.Name + ".unity" ? now.Name + ".unity"
                    : file.StartsWith(LayoutFiles.Folder + "/" + m.Name + "/", StringComparison.Ordinal) ? LayoutFiles.Folder + "/" + now.Name + file.Substring(LayoutFiles.Folder.Length + 1 + m.Name.Length)
                    : file;
                var models = Read();
                var renamed = Entry(now, foreign.Select(Now).ToList());
                if (byHand) renamed["byHand"] = true;
                models[guid] = renamed;
                Write(models);
            };
        }

        internal static void Forget(string sceneGuid)
        {
            var models = Read();
            if (models.Remove(sceneGuid)) Write(models);
        }

        // ── whose the files are ──────────────────────────────────────────────

        /// <summary>Every file of a folder with its time and size. Not Unity's .meta, nor the thumbnail, drawn after a save.</summary>
        internal static Dictionary<string, string> Look(string folder)
        {
            string full = Path.GetFullPath(Path.Combine(ResultsOutput.ProjectRoot, folder));
            if (!Directory.Exists(full)) return new Dictionary<string, string>();
            return new DirectoryInfo(full).GetFiles("*", SearchOption.AllDirectories)
                .Where(f => !f.Name.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) && f.Name != SimuLeanModelCard.ThumbnailName)
                .ToDictionary(f => f.FullName.Substring(full.Length + 1).Replace('\\', '/'),
                              f => f.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture) + ":" + f.Length.ToString(CultureInfo.InvariantCulture));
        }

        // the file of a run that ended after its command had answered is the commands' too
        private static List<string> Foreign(JObject entry, string folder)
            => Look(folder).Where(f => (string)entry["files"][f.Key] != f.Value && !SimuLeanCommands.WroteAsItStands(folder + "/" + f.Key)).Select(f => f.Key).OrderBy(f => f, StringComparer.Ordinal).ToList();

        /// <summary>The files of the models made, before a command: with it <see cref="After"/> knows what the command wrote. Null when
        /// there are none.</summary>
        internal static Dictionary<string, (string scene, Dictionary<string, string> files)> Before()
        {
            var models = Read();
            if (models.Count == 0) return null;
            if (!loaded)
            {
                Loaded();
                models = Read();
            }
            if (NoteHands(models)) Write(models);
            return models.Properties().ToDictionary(p => p.Name, p => ((string)p.Value["scene"], Look(FolderOf((string)p.Value["scene"]))));
        }

        /// <summary>After the command: what it wrote in those models is the commands', except over somebody else's file, and so is
        /// what it leaves unsaved.</summary>
        internal static void After(Dictionary<string, (string scene, Dictionary<string, string> files)> before)
        {
            if (!Note(before)) return;
            rounds = 3;
            AroundLater();
        }

        private static bool Note(Dictionary<string, (string scene, Dictionary<string, string> files)> before)
        {
            var models = Read();
            if (models.Count == 0) return false;
            foreach (var p in before ?? new Dictionary<string, (string, Dictionary<string, string>)>())
            {
                if (!(models[p.Key] is JObject entry) || (string)entry["scene"] != p.Value.scene) continue;   // deleted or renamed by the command
                var files = (JObject)entry["files"];
                foreach (var f in Look(FolderOf(p.Value.scene)))
                {
                    p.Value.files.TryGetValue(f.Key, out string was);
                    if (was == f.Value || was != null && (string)files[f.Key] != was) continue;
                    files[f.Key] = f.Value;
                }
            }
            NoteUnsaved(models);
            Write(models);
            return true;
        }

        // ── work not saved ───────────────────────────────────────────────────

        static AgentModels()
        {
            // a reload and Play make the components build what they build again, and Play counts their changes from nothing: what
            // was there is looked at before
            AssemblyReloadEvents.beforeAssemblyReload += () => { if (!EditorApplication.isPlayingOrWillChangePlaymode) Update(NoteHands); };
            EditorApplication.playModeStateChanged += change =>
            {
                if (change == PlayModeStateChange.EnteredEditMode) NoteAnew();
                else if (change != PlayModeStateChange.EnteredPlayMode) Update(NoteHands);
            };
            EditorApplication.update += Loaded;
            Undo.postprocessModifications += changes =>
            {
                foreach (var c in changes) if (c.currentValue?.target is UnityEngine.Object o) recorded[o.GetHashCode()] = Recorded(o) + 1;
                return changes;
            };
        }

        private static bool loaded;

        // what a reload builds again is nobody's work, and is noted before anything is compared with it
        private static void Loaded()
        {
            EditorApplication.update -= Loaded;
            if (loaded) return;
            loaded = true;
            NoteAnew();
        }

        // The changes told to the undo system as differences (Undo.RecordObject: the handles, most tools), by object. Unity does
        // not add them to its own count of an object's changes.
        private static readonly Dictionary<int, int> recorded = new Dictionary<int, int>();

        private static int Recorded(UnityEngine.Object o) => recorded.TryGetValue(o.GetHashCode(), out int n) ? n : 0;

        // Unity finds those differences at the end of the frame, or when asked
        private static void Settle()
        {
            Undo.FlushUndoRecordObjects();
            EditTick.StepAll();
        }

        private static void NoteAnew() => After(null);

        private static void Update(Func<JObject, bool> work)
        {
            var models = Read();
            if (models.Count > 0 && work(models)) Write(models);
        }

        /// <summary>Whether the editor is in Play (a test says so without entering it).</summary>
        internal static Func<bool> InPlay = () => EditorApplication.isPlaying;

        // Unsaved work that is not as the last command left it is by hand. In Play the scene is not looked at, since what is
        // changed in it there is lost; an asset changed there is not.
        private static bool NoteHands(JObject models)
        {
            Settle();
            bool noted = false;
            foreach (var (entry, folder) in Untouched(models))
            {
                bool byHand = (string)entry["assets"] != Tally(folder)
                              || !InPlay() && OpenIn(folder).Any(s => s.isDirty && (string)entry["left"]?[s.path] != Tally(s))
                              || PrefabStageUtility.GetCurrentPrefabStage() is PrefabStage prefab && prefab.scene.isDirty && Within(prefab.assetPath, folder);
                if (!byHand) continue;
                entry["byHand"] = true;
                noted = true;
            }
            return noted;
        }

        // the work not saved is the commands' as it stands
        private static void NoteUnsaved(JObject models)
        {
            Settle();
            foreach (var (entry, folder) in Untouched(models))
            {
                entry["assets"] = Tally(folder);
                if (InPlay()) continue;
                var left = new JObject();
                foreach (var scene in OpenIn(folder)) left[scene.path] = Tally(scene);
                entry["left"] = left;
            }
        }

        // What a command leaves for later (what a component builds after a change in it, OnValidate) is still the command's. Unity
        // calls it all in one go, at the next update or, with the editor in the background, when somebody comes back to it: what
        // is there just before is compared, and what is there just after is noted.
        private static Dictionary<string, (string scene, Dictionary<string, string> files)> beforeLater;
        private static int rounds;

        private static void AroundLater()
        {
            EditorApplication.delayCall -= BeforeLater;
            EditorApplication.delayCall -= AfterLater;
            EditorApplication.delayCall = (EditorApplication.CallbackFunction)BeforeLater + EditorApplication.delayCall + AfterLater;
        }

        private static void BeforeLater() => beforeLater = Before();

        private static void AfterLater()
        {
            Note(beforeLater);
            if (EditorApplication.delayCall != null && --rounds > 0) AroundLater();   // what was left for later in it
        }

        /// <summary>Somebody's work in <paramref name="scene"/> that no tally tells, such as what they keep from Play.</summary>
        internal static void ByHand(Scene scene) => Update(models =>
        {
            foreach (var (entry, folder) in Untouched(models)) if (Within(scene.path, folder)) entry["byHand"] = true;
            return true;
        });

        private static List<(JObject entry, string folder)> Untouched(JObject models)
            => models.Properties().Where(p => p.Value["byHand"] == null).Select(p => (entry: (JObject)p.Value, folder: FolderOf(AssetDatabase.GUIDToAssetPath(p.Name)))).Where(m => m.folder != null).ToList();

        private static bool Within(string path, string folder) => path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase);

        private static IEnumerable<Scene> OpenIn(string folder)
            => Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).Where(s => s.isLoaded && Within(s.path, folder));

        /// <summary>The objects that are saved with a scene, how many changes were counted in each, and where each one is: what is
        /// changed, added, removed, undone or marked as changed gives another tally. Unity's counts outlive a script
        /// reload, not Play.</summary>
        internal static string Tally(Scene scene)
        {
            int objects = 0;
            ulong sum = 0;
            var components = new List<Component>();
            void Add(UnityEngine.Object o, ulong state)
            {
                objects++;
                sum = unchecked(sum + Mixed((ulong)o.GetHashCode(), state));
            }
            ulong Changes(UnityEngine.Object o) => (ulong)EditorUtility.GetDirtyCount(o) << 32 | (uint)Recorded(o);
            bool Saved(UnityEngine.Object o) => (o.hideFlags & HideFlags.DontSaveInEditor) == 0;
            void Walk(Transform t, ulong place)
            {
                Add(t.gameObject, Changes(t.gameObject));
                t.GetComponents(components);
                foreach (var c in components)
                    if (c == null) objects++;   // its script is missing
                    // a transform by its values: Unity counts a change in it for a child that is not saved too, such as a preview
                    else if (c.GetType() == typeof(Transform)) Add(c, Values(t, place));
                    else if (Saved(c)) Add(c, Changes(c));
                ulong child = Mixed((ulong)t.GetHashCode(), 0);
                foreach (Transform c in t) if (Saved(c.gameObject)) Walk(c, ++child);
            }
            ulong root = 0;
            foreach (var r in scene.GetRootGameObjects()) if (Saved(r)) Walk(r.transform, ++root);
            return FormattableString.Invariant($"{objects}:{sum:x}");
        }

        private static ulong Values(Transform t, ulong place)
        {
            t.GetLocalPositionAndRotation(out var p, out var q);
            var s = t.localScale;
            ulong Two(float a, float b) => (ulong)(uint)BitConverter.SingleToInt32Bits(a) << 32 | (uint)BitConverter.SingleToInt32Bits(b);
            return Mixed(Mixed(Mixed(Mixed(Mixed(place, Two(p.x, p.y)), Two(p.z, q.x)), Two(q.y, q.z)), Two(q.w, s.x)), Two(s.y, s.z));
        }

        // so that the sum of many tells which they were
        private static ulong Mixed(ulong a, ulong b)
        {
            unchecked
            {
                ulong x = a * 0x9e3779b97f4a7c15UL + b;
                x = (x ^ x >> 30) * 0xbf58476d1ce4e5b9UL;
                x = (x ^ x >> 27) * 0x94d049bb133111ebUL;
                return x ^ x >> 31;
            }
        }

        /// <summary>The same of the assets of a folder that have changes not saved; null when there are none. One with none may be unloaded at
        /// any time, so nothing is said of it.</summary>
        internal static string Tally(string folder)
        {
            var unsaved = new List<string>();
            foreach (string file in Look(folder).Keys)
            {
                string path = folder + "/" + file;
                if (file.EndsWith(".unity", StringComparison.OrdinalIgnoreCase) || !AssetDatabase.IsMainAssetAtPathLoaded(path)) continue;
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
                    if (o != null && EditorUtility.IsDirty(o)) unsaved.Add(FormattableString.Invariant($"{file}:{o.GetHashCode():x}:{EditorUtility.GetDirtyCount(o)}:{Recorded(o)}"));
            }
            return unsaved.Count == 0 ? null : string.Join("|", unsaved);
        }

        private static string FolderOf(string scenePath) => string.IsNullOrEmpty(scenePath) ? null : Path.GetDirectoryName(scenePath).Replace('\\', '/');

        // ── whether it may be deleted ────────────────────────────────────────

        /// <summary>Why the commands may not delete <paramref name="m"/>, or null when it is theirs alone.</summary>
        internal static string NotOurs(SimuLeanModels.Model m)
        {
            var models = Read();
            const string ask = "nothing was deleted (it may be the user's work: they can delete it in Models ▸ My models of the SimuLean window)";
            if (!(models[AssetDatabase.AssetPathToGUID(m.ScenePath)] is JObject entry))
            {
                bool replaced = models.Properties().Any(p => string.Equals((string)p.Value["scene"], m.ScenePath, StringComparison.OrdinalIgnoreCase));
                return replaced ? $"'{m.Name}' is not the model that these commands made with that name, but another one in its place: {ask}."
                                : $"'{m.Name}' was not made by simulean_models (new, duplicate or copy_example) in this editor session; having opened it does not count: {ask}.";
            }
            if ((string)entry["scene"] != m.ScenePath || (string)entry["folder"] != AssetDatabase.AssetPathToGUID(m.Folder))
                return $"'{m.Name}' was made by these commands as {(string)entry["scene"]}, and was moved or renamed outside them since: {ask}.";
            if (entry["byHand"] != null) return $"'{m.Name}' was changed in the editor outside these commands: {ask}.";
            var foreign = Foreign(entry, m.Folder);
            if (foreign.Count > 0)
                return $"'{m.Name}' has {(foreign.Count == 1 ? "a file" : foreign.Count + " files")} that these commands did not write, or that changed since they did: " +
                       $"{string.Join(", ", foreign.Take(5))}{(foreign.Count > 5 ? ", …" : "")}: {ask}. A file of your own in it: move it out of {m.Folder} first.";
            return null;
        }
    }
}
