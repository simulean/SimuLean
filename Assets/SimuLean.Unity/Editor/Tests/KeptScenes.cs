using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The small models that each release left as Unity saved them, with their figures: <c>StandaloneTests/versiontests/scenes/&lt;version&gt;.zip</c>,
    /// a folder for each model (<c>&lt;Pack&gt;.&lt;Model&gt;</c> when it needs a pack) and <c>&lt;Model&gt;.figures.txt</c> beside it. The next versions
    /// open and run them (<see cref="KeptScenesTests"/>). A release writes its own from those of the last one (<see cref="Write"/>).
    /// </summary>
    public static class KeptScenes
    {
        internal const string Zips = "StandaloneTests/versiontests/scenes", Folder = "Assets/__KeptScenes", Figures = ".figures.txt";

        /// <summary>The kept files, the oldest first.</summary>
        internal static List<string> Files()
            => Directory.Exists(Zips) ? Directory.GetFiles(Zips, "*.zip").OrderBy(f => Version.Parse(Path.GetFileNameWithoutExtension(f))).ToList() : new List<string>();

        /// <summary>Unpacks a kept file into <see cref="Folder"/>. Returns its models: name, scene, figures (null: none kept).</summary>
        internal static List<(string name, string scene, string figures)> Bring(string zip)
        {
            Drop();
            var found = new List<(string, string, string)>();
            var figures = new Dictionary<string, string>();
            using (var archive = ZipFile.OpenRead(zip))
                foreach (var e in archive.Entries)
                {
                    if (e.FullName.EndsWith(Figures, StringComparison.Ordinal))
                    {
                        using var r = new StreamReader(e.Open());
                        figures[e.FullName.Substring(0, e.FullName.Length - Figures.Length)] = r.ReadToEnd();
                        continue;
                    }
                    string to = Folder + "/" + e.FullName;
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    e.ExtractToFile(to);
                }
            AssetDatabase.Refresh();
            foreach (string scene in Directory.GetFiles(Folder, "*.unity", SearchOption.AllDirectories).OrderBy(s => s, StringComparer.Ordinal))
            {
                string name = Path.GetFileName(Path.GetDirectoryName(scene));
                found.Add((name, scene.Replace('\\', '/'), figures.TryGetValue(name, out string f) ? f : null));
            }
            return found;
        }

        internal static void Drop()
        {
            if (!Directory.Exists(Folder)) return;
            AssetDatabase.DeleteAsset(Folder);
            if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
            if (File.Exists(Folder + ".meta")) File.Delete(Folder + ".meta");
        }

        /// <summary>Runs the open scene as in a headless run, with seed 1, and gives every statistic of its results.</summary>
        internal static string Run()
        {
            var config = HeadlessSceneRun.Extract();
            config.UseFixedSeed = true;
            config.Seed = 1;
            var run = HeadlessSceneRun.Start(config);
            if (!run.Completion.Wait(120000)) { run.Cancel(); throw new TimeoutException("the run did not end in two minutes"); }
            if (run.Error != null) throw run.Error;
            var seen = new Dictionary<string, int>();
            var text = new StringBuilder();
            foreach (var o in run.Results.Objects)
            {
                string of = o.Scope + " " + o.Name;
                seen.TryGetValue(of, out int n);
                seen[of] = n + 1;
                foreach (var m in o.Metrics) text.Append(of).Append(n > 0 ? "#" + n : "").Append('\t').Append(m.Key).Append('\t').Append(m.Value.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
            }
            return text.ToString();
        }

        /// <summary>The statistics of <paramref name="was"/> that are others in <paramref name="now"/>, or are not there; one that is new is no difference.</summary>
        internal static List<string> Differences(string was, string now)
        {
            Dictionary<string, double> Read(string text) => text.Split('\n').Where(l => l.Length > 0).Select(l => l.Split('\t'))
                .ToDictionary(p => p[0] + " " + p[1], p => double.Parse(p[2], CultureInfo.InvariantCulture));
            var after = Read(now);
            var others = new List<string>();
            foreach (var b in Read(was))
            {
                if (!after.TryGetValue(b.Key, out double a)) others.Add($"{b.Key}: {b.Value.ToString("G6", CultureInfo.InvariantCulture)} -> none");
                else if (!(a.Equals(b.Value) || Math.Abs(a - b.Value) <= 1e-6 * Math.Max(1, Math.Abs(b.Value))))
                    others.Add($"{b.Key}: {b.Value.ToString("G6", CultureInfo.InvariantCulture)} -> {a.ToString("G6", CultureInfo.InvariantCulture)}");
            }
            return others;
        }

        /// <summary>The folder with the models of a version, as one file: the same models give the same file.</summary>
        internal static void Pack(string zip, IReadOnlyDictionary<string, string> figures)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(zip));
            if (File.Exists(zip)) File.Delete(zip);
            using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
            void Add(string name, byte[] bytes)
            {
                var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var to = entry.Open();
                to.Write(bytes, 0, bytes.Length);
            }
            foreach (string file in Directory.GetFiles(Folder, "*", SearchOption.AllDirectories).Select(f => f.Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal))
                if (!file.EndsWith(".png") && !file.EndsWith(".png.meta")) Add(file.Substring(Folder.Length + 1), File.ReadAllBytes(file));
            foreach (var f in figures.OrderBy(f => f.Key, StringComparer.Ordinal)) Add(f.Key + Figures, Encoding.UTF8.GetBytes(f.Value));
        }

        /// <summary>For a release, once its version is set: the models of the last one, opened, saved and run by this one. Open no scene of
        /// yours with changes. To keep one more model, add its folder to the file of the release.</summary>
        public static string Write()
        {
            string to = $"{Zips}/{SimuLean.Serialization.SimuLeanVersion.Current}.zip", last = Files().Last();
            if (File.Exists(to)) throw new InvalidOperationException($"{to} is there already: that release wrote it.");
            if (Enumerable.Range(0, SceneManager.sceneCount).Any(i => SceneManager.GetSceneAt(i).isDirty)) throw new InvalidOperationException("A scene is open with changes.");
            var figures = new Dictionary<string, string>();
            try
            {
                foreach (var (name, scene, _) in Bring(last))
                {
                    if (name.IndexOf('.') is int dot && dot > 0 && !LibraryModels.IsInstalled(name.Substring(0, dot))) throw new InvalidOperationException($"{name} needs its pack.");
                    var open = EditorSceneManager.OpenScene(scene, OpenSceneMode.Single);
                    EditorSceneManager.MarkSceneDirty(open);
                    if (!EditorSceneManager.SaveScene(open)) throw new IOException($"{scene} was not saved.");
                    figures[name] = Run();
                }
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Pack(to, figures);
            }
            finally { Drop(); }
            return $"{to}: {figures.Count} models, {new FileInfo(to).Length / 1024} KB";
        }
    }
}
