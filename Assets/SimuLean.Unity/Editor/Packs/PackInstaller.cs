using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>What the project has of a pack's content.</summary>
    public enum PackState
    {
        /// <summary>Its folder is in the project with the content this core's release has for it (or it is the
        /// development tree's: no version).</summary>
        Installed,
        /// <summary>The classification gives it content and its folder is not in the project.</summary>
        NotInstalled,
        /// <summary>Its folder is of another release than the core.</summary>
        UpdateAvailable,
    }

    /// <summary>A pack's state as the Library and <c>simulean_packs</c> show it.</summary>
    public sealed class PackStatus
    {
        public string Pack;
        public PackState State;
        /// <summary>The version in its <c>pack.json</c>; empty = the development tree's folder (no release version).</summary>
        public string InstalledVersion = "";
        /// <summary>The release's archive for it (size, hash); null when this version has none.</summary>
        public PackRelease.Archive Archive;
        /// <summary>True when its folder is the development tree's: never installed, updated or removed from here.</summary>
        public bool Development;
        /// <summary>The version of the core: the one a pack must have.</summary>
        public string CoreVersion = "";

        /// <summary>One line: <c>installed 1.5.0</c>, <c>not installed · 105 MB</c>, <c>update available (1.4.0 → 1.5.0)</c>.</summary>
        public string Label()
        {
            string size = Archive != null ? " · " + PackInstaller.Megabytes(Archive.size) : "";
            switch (State)
            {
                case PackState.Installed:
                    return Development ? "installed (in the project's tree)"
                         : InstalledVersion == CoreVersion ? "installed " + InstalledVersion
                         : $"installed {InstalledVersion} (unchanged in {CoreVersion})";
                case PackState.UpdateAvailable: return $"update available ({InstalledVersion} → {CoreVersion}){size}";
                default: return "not installed" + size;
            }
        }
    }

    /// <summary>
    /// Installs, updates and removes the content packs of this release (<c>docs/content-packs-design.md</c>): the
    /// models, prefabs and example scenes of a sector or a module, in <c>Assets/SimuLean.Packs/&lt;Pack&gt;/</c>. Only on an
    /// explicit action of the user (the Library's buttons, <c>simulean_packs</c>): nothing is downloaded when the project
    /// loads or runs. An install downloads the pack's archive from the release of this core's version
    /// (<see cref="PackRelease.Url"/>, built from the release constants), checks its size and SHA-256 against the table
    /// the core came with (<see cref="PackRelease.TablePath"/>), unpacks it with <see cref="PackArchive"/> into a staging
    /// folder outside <c>Assets</c>, checks the pack's name and version, and only then replaces the pack's folder. Until
    /// that last step the project is untouched: a failed, cancelled or refused install changes nothing and says why.
    /// </summary>
    public static class PackInstaller
    {
        [Serializable] sealed class Manifest { public string name = ""; public string version = ""; public string content = ""; }

        /// <summary>The packs with content of their own (the classification's: the sectors with art, the module packs,
        /// the showcases), in the Library's order.</summary>
        public static IReadOnlyList<string> Packs()
        {
            var table = PackContents.Read();
            var named = new HashSet<string>(table.folders.Select(f => f.pack).Concat(table.assets.Select(a => a.pack)), StringComparer.Ordinal);
            if (Directory.Exists(LibraryModels.PacksRoot))
                foreach (var d in Directory.GetDirectories(LibraryModels.PacksRoot)) named.Add(Path.GetFileName(d));
            named.Remove(SimuLeanPacks.Core);
            var order = SimuLeanPacks.Optional.Concat(new[] { SimuLeanPacks.Showcases }).ToList();
            return named.OrderBy(p => order.IndexOf(p) < 0 ? order.Count : order.IndexOf(p)).ThenBy(p => p, StringComparer.Ordinal).ToList();
        }

        /// <summary>True for a name that can be a pack's folder: letters and digits only.</summary>
        public static bool IsPackName(string pack) => !string.IsNullOrEmpty(pack) && pack.Length <= 64 && pack.All(c => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'));

        public static PackStatus Status(string pack) => Status(pack, Directory.GetCurrentDirectory(), PackRelease.Read(), PackRelease.Version);

        internal static PackStatus Status(string pack, string projectRoot, PackRelease.Table table, string version)
        {
            var status = new PackStatus { Pack = pack, Archive = PackRelease.Of(table, pack, version), CoreVersion = version };
            string folder = Path.Combine(projectRoot, LibraryModels.PacksRoot + pack);
            if (!Directory.Exists(folder)) { status.State = PackState.NotInstalled; return status; }
            var manifest = ReadManifest(Path.Combine(folder, "pack.json"));
            status.InstalledVersion = manifest.version ?? "";
            status.Development = status.InstalledVersion.Length == 0;
            // a release that leaves a pack untouched does not ask for it again: the content decides, not the version
            bool sameContent = status.Archive != null && !string.IsNullOrEmpty(manifest.content) && manifest.content == status.Archive.content;
            status.State = status.Development || status.InstalledVersion == version || sameContent ? PackState.Installed : PackState.UpdateAvailable;
            return status;
        }

        static Manifest ReadManifest(string path)
        {
            try { if (File.Exists(path)) return JsonUtility.FromJson<Manifest>(File.ReadAllText(path)) ?? new Manifest(); }
            catch { /* an unreadable manifest: a folder without a version */ }
            return new Manifest();
        }

        // ── install ──────────────────────────────────────────────────────────

        /// <summary>
        /// Installs (or updates) <paramref name="pack"/> from the release of this core's version, or from
        /// <paramref name="source"/> when given: a folder or a <c>file://</c> / <c>http(s)://</c> address that holds the
        /// release's files, or one archive file — downloaded by hand for a machine that is offline. The archive is checked
        /// the same way wherever it comes from. Returns null when the pack is installed, else why it is not (the project
        /// is then as it was). <paramref name="progress"/> gets a label and a fraction, and returns true to cancel.
        /// </summary>
        public static string Install(string pack, string source = null, Func<string, float, bool> progress = null)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "not while the editor is in Play mode";
            string error = InstallOne(pack, source, progress);
            if (error == null) ContentCame();
            return error;
        }

        static string InstallOne(string pack, string source, Func<string, float, bool> progress)
        {
            var open = OpenScenesOf(pack);
            if (open.Count > 0) return $"a scene of the pack is open ({string.Join(", ", open)}): close it first";
            return InstallFiles(pack, source, PackRelease.Read(), PackRelease.Version, Directory.GetCurrentDirectory(), progress);
        }

        static void ContentCame()
        {
            AssetDatabase.Refresh();
            LibraryModels.Invalidate();
            PackContents.Invalidate();
        }

        /// <summary>How the install of one pack of several ended (<see cref="InstallAll"/>): no error = installed.</summary>
        [Serializable]
        public sealed class Outcome
        {
            public string pack = "";
            public string error = "";
            public bool Installed => string.IsNullOrEmpty(error);
            public string Line => Installed ? $"{pack}: installed" : $"{pack}: not installed — {error}";
        }

        /// <summary>
        /// Installs several packs with one progress bar and one import at the end. Each pack stands alone: one that fails
        /// leaves the others installed; a cancel stops the rest. One outcome per pack, in the order given.
        /// </summary>
        public static List<Outcome> InstallAll(IReadOnlyList<string> packs, string source = null)
        {
            var done = new List<Outcome>();
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return packs.Select(p => new Outcome { pack = p, error = "not while the editor is in Play mode" }).ToList();
            try
            {
                foreach (string pack in packs)
                {
                    if (done.Any(o => o.error == "cancelled")) { done.Add(new Outcome { pack = pack, error = "cancelled" }); continue; }
                    string title = $"SimuLean — {pack} pack" + (packs.Count > 1 ? $" ({done.Count + 1} of {packs.Count})" : "");
                    string error = InstallOne(pack, source, (label, f) => EditorUtility.DisplayCancelableProgressBar(title, label, f));
                    done.Add(new Outcome { pack = pack, error = error ?? "" });
                }
            }
            finally { EditorUtility.ClearProgressBar(); }
            if (done.Any(o => o.Installed)) ContentCame();
            foreach (var o in done)
                Debug.Log(o.Installed ? $"[SimuLean] The {o.pack} pack is installed ({PackRelease.Version})."
                                      : $"[SimuLean] The {o.pack} pack was not installed: {o.error}.");
            return done;
        }

        /// <summary>The download of <paramref name="packs"/> in all; 0 when the release lists none of them.</summary>
        public static long DownloadOf(IEnumerable<string> packs)
        {
            var table = PackRelease.Read();
            return packs.Distinct().Sum(p => PackRelease.Of(table, p, PackRelease.Version)?.size ?? 0L);
        }

        /// <summary><c>the Shipbuilding pack (51 MB)</c>, <c>the Showcases and Ports packs (61 MB)</c>.</summary>
        public static string NameWithSize(IReadOnlyList<string> packs)
        {
            string names = packs.Count < 2 ? string.Concat(packs)
                         : string.Join(", ", packs.Take(packs.Count - 1)) + " and " + packs[packs.Count - 1];
            long size = DownloadOf(packs);
            return $"the {names} pack{(packs.Count == 1 ? "" : "s")}" + (size > 0 ? $" ({Megabytes(size)})" : "");
        }

        /// <summary>
        /// Before a scene that takes models from packs which are not installed is opened: asks, installs them and says what
        /// failed. True = go on and open it: they are installed or, with <paramref name="canOpenWithout"/>, the user chose
        /// to open it without them.
        /// </summary>
        public static bool OfferForScene(string scene, IReadOnlyList<string> missing, bool canOpenWithout)
        {
            if (missing.Count == 0) return true;
            string title = "SimuLean — " + scene, what = NameWithSize(missing);
            string verb = missing.Count == 1 ? "is" : "are";
            var table = PackRelease.Read();
            bool listed = missing.All(p => PackRelease.Of(table, p, PackRelease.Version) != null);
            string without = "Without it the model runs, but its objects are drawn incomplete and the Console warns of missing prefabs.";
            if (!listed)
            {
                string no = $"'{scene}' uses {what}, which {verb} not installed, and this SimuLean ({PackRelease.Version}) lists no archive for " +
                            "it: packs are installed from a release.";
                if (canOpenWithout) return EditorUtility.DisplayDialog(title, no + "\n\n" + without, "Open without", "Cancel");
                EditorUtility.DisplayDialog(title, no, "OK");
                return false;
            }
            string ask = $"'{scene}' uses {what}, which {verb} not installed.\n\nDownload from the SimuLean {PackRelease.Version} release, " +
                         "install and open the scene?";
            if (canOpenWithout)
            {
                int pick = EditorUtility.DisplayDialogComplex(title, ask + "\n\n" + without, "Install and open", "Cancel", "Open without");
                if (pick == 1) return false;
                if (pick == 2) return true;
            }
            else if (!EditorUtility.DisplayDialog(title, ask, "Install and open", "Cancel")) return false;
            var failed = InstallAll(missing).Where(o => !o.Installed).ToList();
            if (failed.Count == 0) return true;
            if (failed.Any(o => o.error != "cancelled"))
                EditorUtility.DisplayDialog(title, "Not every pack was installed, so the scene was not opened:\n\n" + string.Join("\n", failed.Select(o => o.Line)), "OK");
            return false;
        }

        /// <summary>The file work of an install, without the asset database: testable against any folder as the project.</summary>
        internal static string InstallFiles(string pack, string source, PackRelease.Table table, string version, string projectRoot,
                                            Func<string, float, bool> progress = null, Action<Action> onMainThread = null)
        {
            if (!IsPackName(pack)) return $"'{pack}' is not a pack's name";
            var current = Status(pack, projectRoot, table, version);
            if (current.Development)
                return $"the {pack} pack is in the project's tree (its pack.json has no release version): it is not replaced from here";
            var expected = current.Archive;
            if (expected == null)
                return table.version != version
                    ? $"this SimuLean ({version}) has no pack archives listed ({PackRelease.TablePath} is of " +
                      $"{(string.IsNullOrEmpty(table.version) ? "no release" : "release " + table.version)}): packs are installed from a release"
                    : $"release {version} has no archive for the {pack} pack";
            string name = PackRelease.ArchiveName(pack, version);
            if (expected.file != name) return $"the release lists '{expected.file}' for the {pack} pack; its archive is {name}";

            string work = Path.Combine(projectRoot, "Temp", "SimuLeanPacks", pack);
            try
            {
                if (Directory.Exists(work)) PackArchive.Patiently(() => Directory.Delete(work, true));
                Directory.CreateDirectory(work);
                string archive = Path.Combine(work, name);
                string where = Locate(pack, source, version, out string refused);
                if (refused != null) return refused;
                string fetch = Fetch(where, archive, expected.size, f => progress != null && progress($"Downloading {name} — {Megabytes((long)(f * expected.size))} of {Megabytes(expected.size)}", 0.7f * f));
                if (fetch != null) return fetch;

                if (progress != null && progress("Checking " + name, 0.72f)) return "cancelled";
                long size = new FileInfo(archive).Length;
                if (size != expected.size)
                    return $"{name} is {size} bytes, the release's is {expected.size}: the download is incomplete or not this release's file (nothing was installed)";
                string hash = Sha256(archive);
                if (!string.Equals(hash, expected.sha256, StringComparison.OrdinalIgnoreCase))
                    return $"the checksum of {name} does not match the release's (SHA-256 {hash}, expected {expected.sha256}): nothing was installed";

                if (progress != null && progress("Unpacking " + name, 0.75f)) return "cancelled";
                string staging = Path.Combine(work, "staging");
                PackArchive.Unpack(archive, pack, staging);
                string tree = Path.Combine(staging, "tree");
                string staged = Path.Combine(tree, (LibraryModels.PacksRoot + pack).Replace('/', Path.DirectorySeparatorChar));
                var manifest = ReadManifest(Path.Combine(staged, "pack.json"));
                if (manifest.name != pack) return $"the archive holds the pack '{manifest.name}', not {pack}: nothing was installed";
                if (manifest.version != version)
                    return $"the archive is of SimuLean {(string.IsNullOrEmpty(manifest.version) ? "(no version)" : manifest.version)}, " +
                           $"this project is {version}: a pack is installed from its own release (nothing was installed)";

                if (progress != null && progress("Installing " + pack, 0.9f)) return "cancelled";
                // the one step that changes the project: on the editor's thread when the rest ran beside it
                if (onMainThread != null) onMainThread(() => Replace(pack, tree, projectRoot, Path.Combine(work, "previous")));
                else Replace(pack, tree, projectRoot, Path.Combine(work, "previous"));
                return null;
            }
            catch (InvalidDataException e) { return e.Message + " (nothing was installed)"; }
            catch (Exception e) { return $"the install failed: {e.GetBaseException().Message}"; }
            finally { try { if (Directory.Exists(work)) Directory.Delete(work, true); } catch { /* left in Temp, cleared by the editor */ } }
        }

        // ── an install beside the editor's thread (the commands: a download must not hold the editor) ─────────────────

        /// <summary>The install started with <see cref="StartInstall"/>: running, installed or failed, and why.</summary>
        public sealed class Job
        {
            public string Pack = "";
            /// <summary><c>running</c>, <c>installed</c> or <c>failed</c>.</summary>
            public string State = "running";
            public string Error;
        }

        // hands one action to the editor's thread and waits for it there
        sealed class MainThread
        {
            Action pending;
            Exception error;
            readonly ManualResetEventSlim done = new ManualResetEventSlim(false);

            public void Run(Action action)
            {
                error = null;
                done.Reset();
                Volatile.Write(ref pending, action);
                done.Wait();
                if (error != null) throw error;
            }

            public void Pump()
            {
                var action = Interlocked.Exchange(ref pending, null);
                if (action == null) return;
                try { action(); } catch (Exception e) { error = e; }
                done.Set();
            }
        }

        static Job job;
        static Task<string> jobTask;
        static MainThread jobGate;
        static bool jobRefreshes;

        /// <summary>The last install started with <see cref="StartInstall"/> (null: none in this editor session).</summary>
        public static Job CurrentJob => job;

        /// <summary>
        /// Starts an install like <see cref="Install"/> and returns at once: the download, the check and the unpacking
        /// run beside the editor's thread, the pack's folder is replaced on it, and <see cref="CurrentJob"/> says how it
        /// went. Null when started, else why not (one install at a time).
        /// </summary>
        public static string StartInstall(string pack, string source = null)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "not while the editor is in Play mode";
            var open = OpenScenesOf(pack);
            if (open.Count > 0) return $"a scene of the pack is open ({string.Join(", ", open)}): close it first";
            string error = StartInstallFiles(pack, source, PackRelease.Read(), PackRelease.Version, Directory.GetCurrentDirectory());
            if (error != null) return error;
            jobRefreshes = true;
            EditorApplication.update += PumpFromEditor;
            return null;
        }

        static void PumpFromEditor()
        {
            if (PumpJob()) EditorApplication.update -= PumpFromEditor;
        }

        internal static string StartInstallFiles(string pack, string source, PackRelease.Table table, string version, string projectRoot)
        {
            if (jobTask != null && !jobTask.IsCompleted) return $"the {job.Pack} pack is being installed: one install at a time";
            if (!IsPackName(pack)) return $"'{pack}' is not a pack's name";
            job = new Job { Pack = pack };
            var gate = jobGate = new MainThread();
            jobRefreshes = false;
            jobTask = Task.Run(() => InstallFiles(pack, source, table, version, projectRoot, null, gate.Run));
            return null;
        }

        /// <summary>The editor's side of a started install: runs the step that waits for this thread and, once the install
        /// has ended, records how. True when there is nothing left to do.</summary>
        internal static bool PumpJob()
        {
            if (jobTask == null) return true;
            jobGate.Pump();
            if (!jobTask.IsCompleted) return false;
            string error;
            try { error = jobTask.GetAwaiter().GetResult(); }
            catch (Exception e) { error = "the install failed: " + e.GetBaseException().Message; }
            jobTask = null;
            job.Error = error;
            job.State = error == null ? "installed" : "failed";
            if (jobRefreshes)
            {
                if (error == null) { AssetDatabase.Refresh(); LibraryModels.Invalidate(); PackContents.Invalidate(); }
                Debug.Log(error == null ? $"[SimuLean] The {job.Pack} pack is installed ({PackRelease.Version})."
                                        : $"[SimuLean] The {job.Pack} pack was not installed: {error}. The project is unchanged.");
            }
            return true;
        }

        // where the archive is read from: the release (no source), or the user's folder, address or file
        static string Locate(string pack, string source, string version, out string refused)
        {
            refused = null;
            string name = PackRelease.ArchiveName(pack, version);
            if (string.IsNullOrWhiteSpace(source)) return $"{RunnerRelease.Repository}/releases/download/v{version}/{name}";
            string s = source.Trim();
            bool web = s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            if (!web && s.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) s = new Uri(s).LocalPath;
            if (s.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase))
            {
                // one file: its name says the pack and the release it belongs to
                string file = s.Substring(s.Replace('\\', '/').LastIndexOf('/') + 1);
                if (!string.Equals(file, name, StringComparison.Ordinal))
                    refused = $"'{file}' is not this release's archive of the {pack} pack ({name}): a pack is installed from the release " +
                              $"of the project's own version ({version})";
                return s;
            }
            return web ? s.TrimEnd('/') + "/" + name : Path.Combine(s, name);
        }

        // copies the archive to a local file, never more than the release's size; null when done, else why not
        static string Fetch(string where, string file, long expected, Func<float, bool> cancel)
        {
            bool web = where.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || where.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            if (!web && !File.Exists(where)) return $"no archive at {where}";
            long done = 0;
            using (var stop = new CancellationTokenSource())
            {
                // off the main thread, which shows the progress: an editor's main thread never waits inside an HTTP call
                var task = Task.Run(() =>
                {
                    var buffer = new byte[1 << 16];
                    using (var output = File.Create(file))
                    {
                        if (!web) { using (var input = File.OpenRead(where)) return Copy(input, output, buffer, expected, ref done, stop.Token); }
                        using (var http = new System.Net.Http.HttpClient { Timeout = Timeout.InfiniteTimeSpan })
                        using (var response = http.GetAsync(where, System.Net.Http.HttpCompletionOption.ResponseHeadersRead, stop.Token).GetAwaiter().GetResult())
                        {
                            if (!response.IsSuccessStatusCode)
                                return (int)response.StatusCode == 404
                                    ? $"the release has no such file ({where}): HTTP 404"
                                    : $"HTTP {(int)response.StatusCode} for {where}";
                            using (var input = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                                return Copy(input, output, buffer, expected, ref done, stop.Token);
                        }
                    }
                });
                while (!task.IsCompleted)
                {
                    Thread.Sleep(50);
                    if (cancel != null && cancel(expected > 0 ? Mathf.Clamp01(Interlocked.Read(ref done) / (float)expected) : 0f)) stop.Cancel();
                }
                try
                {
                    string error = task.GetAwaiter().GetResult();
                    return stop.IsCancellationRequested ? "cancelled" : error;
                }
                catch (OperationCanceledException) { return "cancelled"; }
                catch (Exception e)
                {
                    return stop.IsCancellationRequested ? "cancelled"
                        : $"the download failed ({e.GetBaseException().Message}): check the connection, or download {where} by hand and use Install from file";
                }
            }
        }

        static string Copy(Stream input, Stream output, byte[] buffer, long expected, ref long done, CancellationToken stop)
        {
            int n;
            while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                stop.ThrowIfCancellationRequested();
                if (Interlocked.Add(ref done, n) > expected) return $"the file is larger than the release's archive ({expected} bytes): nothing was installed";
                output.Write(buffer, 0, n);
            }
            return null;
        }

        internal static string Sha256(string file)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(file))
                return string.Concat(sha.ComputeHash(stream).Select(b => b.ToString("x2")));
        }

        // the staged tree takes the place of the pack's folder; a failure half-way puts the previous folder back
        static void Replace(string pack, string tree, string projectRoot, string previous)
        {
            string rel = (LibraryModels.PacksRoot + pack).Replace('/', Path.DirectorySeparatorChar);
            string target = Path.Combine(projectRoot, rel), staged = Path.Combine(tree, rel);
            string packsRoot = Path.Combine(projectRoot, LibraryModels.PacksRoot.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(packsRoot);
            bool had = Directory.Exists(target);
            string meta = target + ".meta", previousMeta = previous + ".meta";
            try
            {
                if (had)
                {
                    PackArchive.Patiently(() => Directory.Move(target, previous));
                    if (File.Exists(meta)) PackArchive.Patiently(() => File.Move(meta, previousMeta));
                }
                PackArchive.MoveFolder(staged, target);
                PackArchive.Patiently(() => File.Move(staged + ".meta", meta));
            }
            catch
            {
                // whatever step failed: the previous folder and its .meta go back where they were
                if (Directory.Exists(previous))
                {
                    if (Directory.Exists(target)) PackArchive.Patiently(() => Directory.Delete(target, true));
                    PackArchive.Patiently(() => Directory.Move(previous, target));
                }
                else if (!had && Directory.Exists(target)) PackArchive.Patiently(() => Directory.Delete(target, true));
                if (File.Exists(previousMeta)) { if (File.Exists(meta)) File.Delete(meta); File.Move(previousMeta, meta); }
                else if (!had && File.Exists(meta)) File.Delete(meta);
                throw;
            }
            // the packs' own folder keeps its GUID in every project: its .meta comes with the first pack installed
            string rootMeta = packsRoot + ".meta", stagedRootMeta = Path.Combine(tree, LibraryModels.PacksRoot.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar)) + ".meta";
            if (!File.Exists(rootMeta) && File.Exists(stagedRootMeta)) PackArchive.Patiently(() => File.Move(stagedRootMeta, rootMeta));
        }

        // ── remove ───────────────────────────────────────────────────────────

        /// <summary>Removes an installed pack: its folder goes to the system's bin. Null when done, else why not. A pack
        /// of the development tree (no release version) is not removed from here.</summary>
        public static string Remove(string pack)
        {
            if (!IsPackName(pack)) return $"'{pack}' is not a pack's name";
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "not while the editor is in Play mode";
            var status = Status(pack);
            if (status.State == PackState.NotInstalled) return $"the {pack} pack is not installed";
            if (status.Development)
                return $"the {pack} pack is in the project's tree (its pack.json has no release version): it is not removed from here";
            var open = OpenScenesOf(pack);
            if (open.Count > 0) return $"a scene of the pack is open ({string.Join(", ", open)}): close it first";
            string folder = LibraryModels.PacksRoot + pack;
            if (!AssetDatabase.MoveAssetToTrash(folder)) return $"{folder} could not be moved to the bin";
            AssetDatabase.Refresh();
            LibraryModels.Invalidate();
            PackContents.Invalidate();
            return null;
        }

        static List<string> OpenScenesOf(string pack)
        {
            string home = LibraryModels.PacksRoot + pack + "/";
            var open = new List<string>();
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                string path = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).path;
                if (!string.IsNullOrEmpty(path) && path.StartsWith(home, StringComparison.Ordinal)) open.Add(Path.GetFileNameWithoutExtension(path));
            }
            return open;
        }

        // ── the user's actions ───────────────────────────────────────────────

        /// <summary>The Library's Install / Update button: downloads with a progress bar that can cancel, then says the
        /// outcome. <paramref name="source"/> = an archive file chosen by the user (Install from file).</summary>
        public static bool InstallWithProgress(string pack, string source = null)
        {
            string error;
            try { error = Install(pack, source, (label, f) => EditorUtility.DisplayCancelableProgressBar("SimuLean — " + pack + " pack", label, f)); }
            finally { EditorUtility.ClearProgressBar(); }
            if (error == null)
            {
                Debug.Log($"[SimuLean] The {pack} pack is installed ({PackRelease.Version}).");
                // the bar closes on success as on a cancel: the outcome is said, not left to the Console
                EditorUtility.DisplayDialog("SimuLean — " + pack + " pack",
                    $"The {pack} pack ({PackRelease.Version}) is installed.\n\nIts models and presets are in the Library.", "OK");
                return true;
            }
            if (error != "cancelled")
                EditorUtility.DisplayDialog("SimuLean — " + pack + " pack", $"The {pack} pack was not installed: {error}.\n\nThe project is unchanged.", "OK");
            return false;
        }

        /// <summary>Asks, then installs: what a click on a preset of a pack that is not installed offers.</summary>
        public static bool OfferInstall(string pack)
        {
            var status = Status(pack);
            if (status.Archive == null)
            {
                EditorUtility.DisplayDialog("SimuLean — " + pack + " pack",
                    $"The {pack} pack is not installed, and this SimuLean ({PackRelease.Version}) lists no archive for it: packs are " +
                    "installed from a release (Library ▸ Packs ▸ Install from file, with the archive of this version).", "OK");
                return false;
            }
            return EditorUtility.DisplayDialog("SimuLean — " + pack + " pack",
                       $"The {pack} pack ({Megabytes(status.Archive.size)}) is not installed: its presets need its models.\n\n" +
                       $"Download it from the SimuLean {PackRelease.Version} release and install it now?", "Install", "Cancel")
                   && InstallWithProgress(pack);
        }

        public static string Megabytes(long bytes) => (bytes / 1e6).ToString(bytes < 10e6 ? "0.0" : "0", System.Globalization.CultureInfo.InvariantCulture) + " MB";

        /// <summary>
        /// Installs packs in a batch editor: <c>-executeMethod SimuLean.Unity.Editor.PackInstaller.InstallFromCommandLine
        /// -packSource &lt;folder or address&gt; [-packs A,B]</c> (default: every pack the release lists). The release's
        /// fresh-import check uses it with the folder of the archives it has just built. Exits 1 when a pack fails.
        /// </summary>
        public static void InstallFromCommandLine()
        {
            var args = Environment.GetCommandLineArgs();
            string Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
            string source = Arg("-packSource");
            var packs = (Arg("-packs") ?? "").Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            if (packs.Count == 0) packs = PackRelease.Read().packs.Select(a => a.name).ToList();
            int failed = 0;
            foreach (string pack in packs)
            {
                string error = Install(pack, source);
                if (error != null) failed++;
                Debug.Log(error == null ? $"[SimuLean] pack {pack}: installed" : $"[SimuLean] pack {pack}: NOT installed — {error}");
            }
            if (packs.Count == 0) { Debug.Log("[SimuLean] no pack to install: the release lists none"); failed++; }
            if (Application.isBatchMode) EditorApplication.Exit(failed > 0 ? 1 : 0);
        }
    }
}
