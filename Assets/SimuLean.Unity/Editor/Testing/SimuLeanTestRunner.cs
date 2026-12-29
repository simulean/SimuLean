using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Starts the EditMode tests from code (MCP <c>eval</c>, scripts) without ever blocking the editor:
    /// <list type="bullet">
    /// <item>Unity's Test Runner first asks "Scene(s) Have Been Modified" whenever an open scene has unsaved changes.
    /// That modal dialog stalls the editor's main thread, and with it every MCP command, until a human answers it.
    /// <see cref="Start"/> checks the open scenes first and does not start while one is modified. It returns the
    /// scenes instead: save them (if they are yours) or ask the user.</item>
    /// <item>The run is asynchronous. The call returns at once and the results go to <see cref="ResultsPath"/>
    /// (JSON: <c>status</c> running / completed / blocked, <c>full</c>, <c>startedUtc</c> ticks, counts, failures), read by
    /// <see cref="Status"/>.</item>
    /// <item>The commit gate (<c>.claude/hooks/test-gate.ps1</c>) accepts a <b>full</b> run (no filter) completed with no
    /// failure and no skipped test, whose working-tree fingerprint (<c>treeFp</c>, taken by the gate's own script when
    /// the run starts) still matches, instead of the batch run that needs the editor closed. A full run is also kept in
    /// <see cref="FullResultsPath"/>, which a later filtered or refused run never overwrites.</item>
    /// <item>Tests must leave the open scenes untouched (a full run left objects in the scene open in the
    /// editor, and dirtied it). The scenes open before each test are compared after it: an object left in one is a
    /// failure of that test, and it is removed; the whole run is checked again at its end (objects created a tick
    /// later). A scene the run left modified is reported too (<c>dirtied</c>: Unity cannot mark it clean again).</item>
    /// <item>The asset database is refreshed first: an edited script the unfocused editor has not imported yet is
    /// compiled before any test runs (the call then answers "blocked: compiling"; call again once it is done).</item>
    /// </list>
    /// Use from the Unity MCP: <c>return SimuLean.Unity.Editor.SimuLeanTestRunner.Start("LevelLuffingCraneViewTests");</c>,
    /// then poll <c>return SimuLean.Unity.Editor.SimuLeanTestRunner.Status();</c>. Also <i>SimuLean ▸ Maintenance ▸
    /// Run EditMode Tests (Safe)</i>.
    /// </summary>
    public static class SimuLeanTestRunner
    {
        public const string ResultsPath = "Temp/simulean_test_results.json";
        public const string FullResultsPath = "Temp/simulean_test_results_full.json";

        private static TestRunnerApi api;
        private static Collector collector;

        private const string SavedRunKey = "SimuLean.TestRunner.SavedRun";
        /// <summary>After a reload, a run Unity's runner no longer has is reported aborted once it has been gone this long (s).</summary>
        // Unity's runner lists no run for a while after the reload, before it goes on (seconds on a focused editor)
        private const double GoneSeconds = 90.0;
        /// <summary>When Unity's runner cannot be asked, a resumed run without a callback for this long (s) is gone.</summary>
        internal const double NoCallbackSeconds = 120.0;
        /// <summary>A run Unity's runner still lists but that gave no callback for this long (s) is stuck.</summary>
        internal const double StuckSeconds = 1800.0;
        /// <summary>A run that gave no callback for this long (s) and that Unity's runner does not have is lost.</summary>
        private const double LostSeconds = 10.0;

        // A domain reload (a recompile, the editor entering Play) drops the collector and its callbacks, but Unity's runner
        // keeps its job and goes on with an EditMode run after a recompile: marking every run 'aborted' at the reload
        // reported runs that then finished. So the run's state crosses the reload (SessionState), the callbacks are
        // registered again and the run stays 'running'; it is aborted only when Unity's runner has no run any more (Play
        // mode ended it) — or when nothing of it was saved (a status file left by another editor session).
        [InitializeOnLoadMethod]
        private static void ResumeRunAfterReload()
        {
            // an asset import worker is an editor process of its own on the same project: it loads this class, has no run
            // and must not judge the main editor's (its domain loading mid-run wrote 'aborted' over a run in progress)
            if (AssetDatabase.IsAssetImportWorkerProcess()) return;
            string saved = SessionState.GetString(SavedRunKey, "");
            SessionState.EraseString(SavedRunKey);
            AssemblyReloadEvents.beforeAssemblyReload += SaveRunBeforeReload;
            try
            {
                if (!File.Exists(ResultsPath)) return;
                string text = File.ReadAllText(ResultsPath);
                const string running = "{\"status\":\"running\",\"message\":\"";
                if (!text.StartsWith(running, StringComparison.Ordinal)) return;
                var c = Collector.Restore(saved);
                if (c == null)
                {
                    text = "{\"status\":\"aborted\",\"message\":\"a domain reload (Play mode or a recompile) ended the run before its end" +
                           (saved.Length == 0 ? "" : " (its saved state could not be read)") +
                           ": check what entered Play, then start the run again; filter: " + text.Substring(running.Length);
                    File.WriteAllText(ResultsPath, text);
                    return;
                }
                collector = c;
                if (c.Finishing)
                {
                    // the run had ended and only the wait for the user's scenes was cut short
                    c.Running = false;
                    Write("completed", c.Filter, c);
                    return;
                }
                api = ScriptableObject.CreateInstance<TestRunnerApi>();
                api.RegisterCallbacks(c);
                ExternalRunner.Suspended = true;
                c.LastCallback = EditorApplication.timeSinceStartup;
                Write("running", c.Filter, null, c, "resumed after a domain reload");
                WatchResumedRun(c);
            }
            catch (IOException) { }
        }

        private static void SaveRunBeforeReload()
        {
            if (collector != null && collector.Running && collector.Executing) SessionState.SetString(SavedRunKey, collector.Save());
        }

        // a resumed run ends by its own callbacks; when Unity's runner has dropped it instead, it is reported aborted
        private static void WatchResumedRun(Collector c)
        {
            double goneSince = -1;
            EditorApplication.CallbackFunction tick = null;
            tick = () =>
            {
                if (collector != c || !c.Running || c.Finishing) { EditorApplication.update -= tick; return; }
                double now = EditorApplication.timeSinceStartup;
                if (StillRunning(RunActive(), EditorApplication.isPlayingOrWillChangePlaymode, now - c.LastCallback)) { goneSince = -1; return; }
                if (goneSince < 0) goneSince = now;
                if (now - goneSince < GoneSeconds) return;
                EditorApplication.update -= tick;
                c.OnError("a domain reload (Play mode or a recompile) ended the run before its end");
            };
            EditorApplication.update += tick;
        }

        /// <summary>Whether a run that crossed a domain reload is still Unity's to finish: not in Play mode (it ends an
        /// EditMode run), and Unity's runner lists a run (<paramref name="runActive"/>; null when it cannot be asked: then
        /// a callback within <see cref="NoCallbackSeconds"/> is the sign) that is not stuck.</summary>
        internal static bool StillRunning(bool? runActive, bool playMode, double sinceLastCallback)
        {
            if (playMode) return false;
            if (runActive == null) return sinceLastCallback < NoCallbackSeconds;
            return runActive.Value && sinceLastCallback < StuckSeconds;
        }

        private static readonly System.Reflection.MethodInfo isRunActive = typeof(TestRunnerApi).GetMethod("IsRunActive",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
            null, Type.EmptyTypes, null);

        /// <summary>Whether Unity's Test Runner has a run in progress (its own job data, which crosses a domain reload);
        /// null when this version of the test framework cannot be asked.</summary>
        internal static bool? RunActive()
        {
            try { return isRunActive != null ? (bool?)(bool)isRunActive.Invoke(null, null) : null; }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// The empty scene the agents and the tooling park the editor in (switching branches, between tasks). It never holds
        /// anyone's work, so its changes are discarded instead of asked about (<see cref="ModifiedScenes"/> leaves it out).
        /// </summary>
        public const string NeutralScene = "Assets/Scenes/Neutral.unity";

        /// <summary>The open scenes with unsaved changes (path, or "untitled") — the neutral scene is never one: its changes are
        /// discarded (reloaded from disk).</summary>
        public static List<string> ModifiedScenes()
        {
            DiscardNeutralChanges();
            var dirty = new List<string>();
            for (int i = 0; i < EditorSceneManager.sceneCount; i++)
            {
                var s = EditorSceneManager.GetSceneAt(i);
                if (s.isLoaded && s.isDirty) dirty.Add(string.IsNullOrEmpty(s.path) ? $"untitled '{s.name}'" : s.path);
            }
            return dirty;
        }

        /// <summary>As <see cref="ModifiedScenes"/>, without an untitled scene that holds only what the scene set-up put there
        /// (a fresh editor's empty scene is changed by it): what opening another scene would lose. The Test Runner asks
        /// <see cref="ModifiedScenes"/>: its save dialog comes up for that scene too.</summary>
        public static List<string> ScenesWithUnsavedWork()
        {
            var dirty = ModifiedScenes();
            for (int i = 0; i < EditorSceneManager.sceneCount; i++)
            {
                var s = EditorSceneManager.GetSceneAt(i);
                if (s.isLoaded && s.isDirty && string.IsNullOrEmpty(s.path) && HoldsOnlySetUp(s)) dirty.Remove($"untitled '{s.name}'");
            }
            return dirty;
        }

        /// <summary>True when the scene has only the clock with its views, the camera, the light, the floor and empty groups.</summary>
        internal static bool HoldsOnlySetUp(UnityEngine.SceneManagement.Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
                foreach (var c in root.GetComponentsInChildren<Component>(true))
                {
                    if (c == null) return false;   // a missing script
                    if (c is Transform || c is Camera || c is AudioListener || c is Light || c is UnitySimClock || c is SimHud || c is ElementInspector
                        || c is SimVisualDetail || c is SimCameraController || c is SimuLeanFloor) continue;
                    if ((c is Renderer || c is MeshFilter || c is Collider) && c.GetComponentInParent<SimuLeanFloor>(true) != null) continue;
                    if ((c.GetType().Namespace ?? "").StartsWith("UnityEngine.Rendering", StringComparison.Ordinal)) continue;
                    return false;
                }
            return true;
        }

        /// <summary>
        /// Opens the neutral scene (alone) — e.g. before switching branches. Refuses, listing them, when another open scene
        /// has unsaved changes (never saved or discarded here). Returns "opened" or "blocked: …".
        /// </summary>
        public static string OpenNeutral()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "blocked: the editor is in play mode";
            var dirty = ScenesWithUnsavedWork();
            if (dirty.Count > 0) return "blocked: unsaved changes in " + string.Join(", ", dirty);
            EditorSceneManager.OpenScene(NeutralScene, OpenSceneMode.Single);
            return "opened";
        }

        private static void DiscardNeutralChanges()
        {
            for (int i = 0; i < EditorSceneManager.sceneCount; i++)
            {
                var s = EditorSceneManager.GetSceneAt(i);
                if (!s.isLoaded || !s.isDirty || s.path != NeutralScene || EditorApplication.isPlayingOrWillChangePlaymode) continue;
                if (EditorSceneManager.sceneCount == 1) EditorSceneManager.OpenScene(NeutralScene, OpenSceneMode.Single);   // reload from disk
                else EditorSceneManager.CloseScene(s, true);
                return;
            }
        }

        /// <summary>
        /// Starts the EditMode tests whose full name contains <paramref name="filter"/> (empty = all). Returns
        /// "started", or "blocked: …" listing the modified scenes (nothing is started). A run that includes the runner's
        /// own tests (<see cref="RunnerTests"/>; a full run always does) first makes sure the external runner of this
        /// engine version is built (<see cref="ExternalRunner.EnsureBuilt"/>, ~40 s after an engine change; the status is
        /// <c>running</c> with <c>"phase": "building runner"</c> meanwhile), so those tests never find it missing; a runner
        /// that cannot be built is a failure of the run, not a skipped test.
        /// </summary>
        public static string Start(string filter = "")
        {
            // "blocked" never writes the results files: the last run's results (and a passing full run) stay readable
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "blocked: the editor is in play mode";
            if (collector != null && collector.Running)
            {
                // a run Unity's runner dropped without a callback would refuse every later run for good
                bool lost = collector.Executing && !collector.Finishing && RunActive() == false &&
                            EditorApplication.timeSinceStartup - collector.LastCallback > LostSeconds;
                if (!lost) return "already running";
                collector.OnError("it has no run in progress any more");
            }
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return "blocked: the editor is compiling / importing";
            // the unfocused editor does not import edited scripts: never test assemblies older than the sources
            AssetDatabase.Refresh();
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return "blocked: compiling the scripts changed on disk; call again once the editor is idle";
            var dirty = ModifiedScenes();
            if (dirty.Count > 0)
                return "blocked: open scenes have unsaved changes (the Test Runner would stop on a save dialog): " + string.Join(", ", dirty);

            if (api == null) api = ScriptableObject.CreateInstance<TestRunnerApi>();
            if (collector != null) api.UnregisterCallbacks(collector);
            collector = new Collector(filter ?? "", DateTime.UtcNow.Ticks, string.IsNullOrEmpty(filter) ? TreeFingerprint() : "");
            api.RegisterCallbacks(collector);
            if (SelectsRunnerTests(filter))
            {
                var build = ExternalRunner.EnsureBuilt();
                if (!build.IsCompleted)
                {
                    Write("running", filter, null, collector, "building runner");
                    ExecuteAfter(build, filter, collector);
                    return "started";
                }
                NoteRunner(build.Result, collector);
            }
            Write("running", filter, null, collector);
            Execute(filter);
            return "started";
        }

        /// <summary>The fixture of the runner's own tests (they need the runner of this engine version).</summary>
        public const string RunnerTests = "SimuLean.Unity.Editor.Tests.ExternalRunnerTests";

        // true when the filter selects a test of RunnerTests (a part of one of their full names, or a full name)
        private static bool SelectsRunnerTests(string filter)
        {
            if (string.IsNullOrEmpty(filter)) return true;
            var type = typeof(SimuLeanTestRunner).Assembly.GetType(RunnerTests);
            if (type == null) return false;
            foreach (var m in type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
            {
                string name = RunnerTests + "." + m.Name;
                if (name.Contains(filter) || filter.StartsWith(name, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static void Execute(string filter)
        {
            var f = new Filter { testMode = TestMode.EditMode };
            if (!string.IsNullOrEmpty(filter)) f.groupNames = new[] { Escape(filter) };
            if (collector != null) { collector.Executing = true; collector.LastCallback = EditorApplication.timeSinceStartup; }
            api.Execute(new ExecutionSettings(f));
        }

        // no runner for this engine version: the run fails (its tests would only be skipped)
        private static void NoteRunner(string whyNot, Collector c)
        {
            if (whyNot == null) return;
            c.Failed++;
            c.Failures.Add(RunnerTests + ": no external runner for this engine version, so its tests cannot run: " + whyNot);
        }

        // the tests start once the runner's build has ended (checked at each editor tick; the build runs off the main thread)
        private static void ExecuteAfter(System.Threading.Tasks.Task<string> build, string filter, Collector c)
        {
            EditorApplication.CallbackFunction tick = null;
            AssemblyReloadEvents.AssemblyReloadCallback reload = null;
            void Stop() { EditorApplication.update -= tick; AssemblyReloadEvents.beforeAssemblyReload -= reload; }
            tick = () =>
            {
                if (!build.IsCompleted) return;
                Stop();
                var dirty = ModifiedScenes();
                if (dirty.Count > 0)
                {
                    // a scene was changed while the runner was built: the Test Runner would stop on its save dialog
                    c.Running = false;
                    c.Failed++;
                    c.Failures.Add("The EditMode run did not start: open scenes got unsaved changes while the runner was built: " + string.Join(", ", dirty));
                    Write("completed", filter, c);
                    return;
                }
                NoteRunner(build.IsFaulted ? build.Exception?.GetBaseException().Message : build.Result, c);
                Write("running", filter, null, c);
                Execute(filter);
            };
            reload = () =>
            {
                // a recompile ends the wait (the editor's state is lost): the run has to be started again
                Stop();
                c.Running = false;
                Write("interrupted", "a script recompile interrupted the wait for the runner's build: start the run again", null, c);
            };
            EditorApplication.update += tick;
            AssemblyReloadEvents.beforeAssemblyReload += reload;
        }

        /// <summary>
        /// The commit gate's fingerprint of the working tree (<c>test-gate.ps1 treefp</c>: the files the EditMode verdict
        /// covers, including deletions and untracked ones), or "" when it cannot be taken (the gate then ignores the run).
        /// </summary>
        private static string TreeFingerprint()
        {
            try
            {
                string root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                string script = Path.Combine(root, ".claude", "hooks", "test-gate.ps1");
                if (!File.Exists(script)) return "";
                var psi = new System.Diagnostics.ProcessStartInfo("powershell",
                    $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" treefp")
                { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = root };
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(60000) || p.ExitCode != 0) return "";
                    return output.Trim();
                }
            }
            catch (Exception) { return ""; }
        }

        /// <summary>The last run's results file (JSON), or "none".</summary>
        public static string Status() => File.Exists(ResultsPath) ? File.ReadAllText(ResultsPath) : "none";

        [MenuItem(SimuLeanMenu.Checks + "Run EditMode Tests (Safe)", priority = SimuLeanMenu.Maintenance + 3)]
        private static void RunAllFromMenu()
        {
            string r = Start();
            if (r != "started") EditorUtility.DisplayDialog("SimuLean tests", r, "OK");
        }

        // groupNames is a regex on the full test name: match the filter literally
        private static string Escape(string s) => System.Text.RegularExpressions.Regex.Escape(s);

        private static void Write(string status, string message, Collector c = null, Collector started = null, string phase = null)
        {
            var sb = new StringBuilder();
            sb.Append("{\"status\":\"").Append(status).Append("\",\"message\":\"").Append(Json(message)).Append('"');
            if (phase != null) sb.Append(",\"phase\":\"").Append(Json(phase)).Append('"');
            var run = c ?? started;
            if (run != null)
                sb.Append(",\"full\":").Append(run.Full ? "true" : "false").Append(",\"startedUtc\":").Append(run.StartedUtc)
                  .Append(",\"treeFp\":\"").Append(run.TreeFp).Append('"');
            if (c != null)
            {
                sb.Append(",\"passed\":").Append(c.Passed).Append(",\"failed\":").Append(c.Failed)
                  .Append(",\"skipped\":").Append(c.Skipped).Append(",\"failures\":[");
                for (int i = 0; i < c.Failures.Count; i++)
                    sb.Append(i > 0 ? "," : "").Append('"').Append(Json(c.Failures[i])).Append('"');
                sb.Append(']');
            }
            sb.Append('}');
            Directory.CreateDirectory(Path.GetDirectoryName(ResultsPath));
            File.WriteAllText(ResultsPath, sb.ToString());
            if (run != null && run.Full) File.WriteAllText(FullResultsPath, sb.ToString());
        }

        private static string Json(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "\\n");

        // IErrorCallbacks: when Unity's runner aborts (e.g. the editor entered Play mode mid-run) RunFinished never comes, so
        // without OnError the status stayed "running" for good and a caller waited blind
        internal sealed class Collector : IErrorCallbacks
        {
            private const char Separator = '\u0001';

            /// <summary>After the run, the open scenes must keep the same root objects this long before they are checked.</summary>
            private const double SettleSeconds = 3.0;
            /// <summary>The longest the check waits for the scenes to come back and settle.</summary>
            private const double MaxWaitSeconds = 30.0;

            private readonly string filter;
            public readonly long StartedUtc;
            public readonly string TreeFp;
            public string Filter => filter;
            public bool Full => filter.Length == 0;
            public bool Running = true;
            /// <summary>Unity's runner was given the run (false while the external runner is built first).</summary>
            public bool Executing;
            /// <summary>Unity's runner ended the run; only the wait for the user's scenes is left.</summary>
            public bool Finishing;
            /// <summary>The editor time of the last callback of Unity's runner (of the start, before the first).</summary>
            public double LastCallback;
            public int Passed, Failed, Skipped;
            public readonly List<string> Failures = new List<string>();

            // the editor's scenes before the Test Runner swaps them (null after a domain reload: they are not checked then)
            private readonly UserScenes userScenes;

            public Collector(string filter, long startedUtc, string treeFp, bool resumed = false)
            {
                this.filter = filter; StartedUtc = startedUtc; TreeFp = treeFp;
                userScenes = resumed ? null : UserScenes.Take();
            }

            /// <summary>The run so far as one text, to cross a domain reload (<see cref="Restore"/>).</summary>
            public string Save()
            {
                var parts = new List<string> { filter, StartedUtc.ToString(System.Globalization.CultureInfo.InvariantCulture), TreeFp,
                                               Passed.ToString(), Failed.ToString(), Skipped.ToString(), Finishing ? "1" : "0" };
                foreach (string f in Failures) parts.Add(f.Replace(Separator, ' '));
                // base64: the store it crosses the reload in (SessionState) is not trusted with control characters
                return Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join(Separator.ToString(), parts)));
            }

            /// <summary>The run <see cref="Save"/> wrote, given to Unity's runner already; null when the text is not one.</summary>
            public static Collector Restore(string saved)
            {
                if (string.IsNullOrEmpty(saved)) return null;
                string[] p;
                try { p = Encoding.UTF8.GetString(Convert.FromBase64String(saved)).Split(Separator); }
                catch (FormatException) { return null; }
                if (p.Length < 7 || !long.TryParse(p[1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long started) ||
                    !int.TryParse(p[3], out int passed) || !int.TryParse(p[4], out int failed) || !int.TryParse(p[5], out int skipped)) return null;
                // without its tree fingerprint: tests before the reload may have run on the assemblies before a recompile, so
                // the commit gate never counts a run that crossed one
                var c = new Collector(p[0], started, "", resumed: true) { Passed = passed, Failed = failed, Skipped = skipped, Finishing = p[6] == "1", Executing = true };
                for (int i = 7; i < p.Length; i++) c.Failures.Add(p[i]);
                return c;
            }

            private OpenScenes beforeRun, beforeTest;

            // the tests run studies in the editor (results that do not depend on whether the runner is built yet); the runner's
            // own tests turn it on themselves
            public void RunStarted(ITestAdaptor testsToRun) { LastCallback = EditorApplication.timeSinceStartup; beforeRun = OpenScenes.Take(); ExternalRunner.Suspended = true; }

            public void RunFinished(ITestResultAdaptor result)
            {
                if (!Running) return;   // reported aborted already
                Finishing = true;
                if (userScenes == null) Reconcile(result);
                ExternalRunner.Suspended = false;
                string left = beforeRun?.Restore();
                if (left != null) { Failed++; Failures.Add("The EditMode run: " + left); }
                // Unity's Test Runner ran the tests in an untitled scene and puts the user's scenes back after this call:
                // they are checked once it has (completed only then)
                // The scenes come back in steps: Unity's default "Main Camera" appeared in the user's scene more than a second
                // after the paths matched, so the check waits until the open scenes' root objects
                // have stayed the same for SettleSeconds (at most MaxWaitSeconds in all).
                int ticks = 0;
                double since = EditorApplication.timeSinceStartup, stableSince = -1;
                string lastShape = null;
                EditorApplication.CallbackFunction check = null;
                check = () =>
                {
                    double now = EditorApplication.timeSinceStartup;
                    if (!UserScenes.Restored(userScenes) && ++ticks < 600 && now - since < MaxWaitSeconds) return;
                    string shape = UserScenes.Shape();
                    if (shape != lastShape) { lastShape = shape; stableSince = now; }
                    if (now - stableSince < SettleSeconds && now - since < MaxWaitSeconds) return;
                    EditorApplication.update -= check;
                    string changed = UserScenes.Check(userScenes);
                    if (changed != null) { Failed++; Failures.Add("The EditMode run: " + changed); }
                    Running = false;
                    Write("completed", filter, this);
                };
                EditorApplication.update += check;
            }

            // A run that crossed a domain reload: Unity's runner may go on where it was or start the tests again, so the
            // callbacks counted before and after it can miss tests or count them twice. Its final result has every test:
            // the counts are taken from it, and a failed test not in the list yet is added (the failures found by this
            // class — objects left in a scene, no external runner — are kept).
            private void Reconcile(ITestResultAdaptor result)
            {
                var kept = new List<string>();
                foreach (string f in Failures) if (!kept.Contains(f)) kept.Add(f);
                Failures.Clear();
                Failures.AddRange(kept);
                AddFailed(result);
                Passed = result.PassCount;
                Skipped = result.SkipCount + result.InconclusiveCount;
                Failed = Failures.Count;
            }

            private void AddFailed(ITestResultAdaptor result)
            {
                if (result.HasChildren) { foreach (var child in result.Children) AddFailed(child); return; }
                if (result.TestStatus != TestStatus.Failed) return;
                string prefix = result.FullName + ": ";
                foreach (string f in Failures) if (f.StartsWith(prefix, StringComparison.Ordinal)) return;
                Failures.Add(prefix + result.Message);
            }

            public void OnError(string message)
            {
                if (!Running) return;
                ExternalRunner.Suspended = false;
                Running = false;
                Failed++;
                Failures.Add("The EditMode run aborted before its end (Unity's Test Runner: " + message +
                             "); check that nothing entered Play mode or recompiled, then start the run again");
                Write("aborted", filter, this);
            }

            public void TestStarted(ITestAdaptor test) { LastCallback = EditorApplication.timeSinceStartup; if (!test.HasChildren) beforeTest = OpenScenes.Take(); }

            public void TestFinished(ITestResultAdaptor result)
            {
                LastCallback = EditorApplication.timeSinceStartup;
                if (result.HasChildren) return;
                string left = beforeTest?.Restore();
                beforeTest = null;
                if (left != null && result.TestStatus == TestStatus.Passed)
                {
                    Failed++; Failures.Add(result.FullName + ": " + left);
                    return;
                }
                switch (result.TestStatus)
                {
                    case TestStatus.Passed: Passed++; break;
                    case TestStatus.Failed: Failed++; Failures.Add(result.FullName + ": " + result.Message + (left != null ? " — and " + left : "")); break;
                    default: Skipped++; break;
                }
            }
        }

        /// <summary>
        /// The scenes open in the editor when a run starts (none modified: <see cref="Start"/> refuses), by path, with the names
        /// of their root objects. Unity's Test Runner reopens them after the run, and they came back with objects that are
        /// not in the files — a default "Main Camera" in the empty neutral scene, not even marked modified, so the next
        /// save kept it. A scene that comes back different is loaded again from its file; one that is
        /// modified is reported, never discarded.
        /// </summary>
        private sealed class UserScenes
        {
            private readonly List<(string path, bool loaded, List<string> roots)> scenes = new List<(string, bool, List<string>)>();
            private string active;

            public static UserScenes Take()
            {
                var u = new UserScenes { active = EditorSceneManager.GetActiveScene().path };
                for (int i = 0; i < EditorSceneManager.sceneCount; i++)
                {
                    var s = EditorSceneManager.GetSceneAt(i);
                    u.scenes.Add((s.path, s.isLoaded, s.isLoaded ? RootNames(s) : null));
                }
                return u;
            }

            private static List<string> RootNames(UnityEngine.SceneManagement.Scene s)
            {
                var names = new List<string>();
                foreach (var r in s.GetRootGameObjects()) names.Add(r.name);
                names.Sort(StringComparer.Ordinal);
                return names;
            }

            /// <summary>The open scenes and the names of their root objects, as one text (to see when they stop changing).</summary>
            public static string Shape()
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < EditorSceneManager.sceneCount; i++)
                {
                    var s = EditorSceneManager.GetSceneAt(i);
                    sb.Append(s.path).Append(s.isLoaded ? ":" + string.Join(",", RootNames(s)) : ":-").Append('|');
                }
                return sb.ToString();
            }

            /// <summary>True once the editor shows the same scenes (by path) as when the run started.</summary>
            public static bool Restored(UserScenes u)
            {
                if (u == null) return true;
                if (EditorSceneManager.sceneCount != u.scenes.Count) return false;
                for (int i = 0; i < u.scenes.Count; i++) if (EditorSceneManager.GetSceneAt(i).path != u.scenes[i].path) return false;
                return true;
            }

            /// <summary>Reloads the scenes that came back with other root objects; returns the modified ones (or null).</summary>
            public static string Check(UserScenes u)
            {
                if (u == null || !Restored(u) || EditorApplication.isPlayingOrWillChangePlaymode) return null;
                bool reload = false;
                var modified = new List<string>();
                for (int i = 0; i < u.scenes.Count; i++)
                {
                    var (path, loaded, roots) = u.scenes[i];
                    var s = EditorSceneManager.GetSceneAt(i);
                    if (!loaded || !s.isLoaded || string.IsNullOrEmpty(path)) continue;
                    var now = RootNames(s);
                    if (now.Count == roots.Count && now.TrueForAll(n => roots.Contains(n))) continue;
                    if (s.isDirty && path != NeutralScene) modified.Add($"{path} (now {string.Join(", ", now)})");
                    else reload = true;
                }
                if (reload && modified.Count == 0)
                {
                    Debug.Log("[SimuLean] The Test Runner put the open scenes back with objects that are not in their files: reloaded from disk.");
                    for (int i = 0; i < u.scenes.Count; i++)
                    {
                        var (path, loaded, _) = u.scenes[i];
                        if (string.IsNullOrEmpty(path)) continue;
                        var s = EditorSceneManager.OpenScene(path, i == 0 ? OpenSceneMode.Single
                                                                    : loaded ? OpenSceneMode.Additive : OpenSceneMode.AdditiveWithoutLoading);
                        if (s.path == u.active) EditorSceneManager.SetActiveScene(s);
                    }
                }
                return modified.Count > 0 ? "the open scenes came back changed: " + string.Join("; ", modified) : null;
            }
        }

        /// <summary>The root objects of the open scenes, to find (and remove) what a test left in them.</summary>
        private sealed class OpenScenes
        {
            private readonly List<(UnityEngine.SceneManagement.Scene scene, HashSet<GameObject> roots, bool dirty)> scenes =
                new List<(UnityEngine.SceneManagement.Scene, HashSet<GameObject>, bool)>();

            public static OpenScenes Take()
            {
                var o = new OpenScenes();
                for (int i = 0; i < EditorSceneManager.sceneCount; i++)
                {
                    var s = EditorSceneManager.GetSceneAt(i);
                    if (s.isLoaded) o.scenes.Add((s, new HashSet<GameObject>(s.GetRootGameObjects()), s.isDirty));
                }
                return o;
            }

            /// <summary>Removes the root objects added since the snapshot to the scenes still open; returns what was left
            /// ("left … in …"), or null when nothing was.</summary>
            public string Restore()
            {
                var report = new List<string>();
                foreach (var (scene, roots, dirty) in scenes)
                {
                    if (!scene.IsValid() || !scene.isLoaded) continue;
                    var added = new List<GameObject>();
                    foreach (var r in scene.GetRootGameObjects()) if (!roots.Contains(r)) added.Add(r);
                    if (added.Count > 0)
                    {
                        var names = new List<string>();
                        foreach (var go in added) { names.Add(Describe(go)); UnityEngine.Object.DestroyImmediate(go); }
                        report.Add($"left {string.Join(", ", names)} in the open scene '{(string.IsNullOrEmpty(scene.path) ? scene.name : scene.path)}' (removed)");
                    }
                }
                return report.Count > 0 ? string.Join("; ", report) : null;
            }

            // "name [components]" of an object and its children (the organiser groups hold the element left behind)
            private static string Describe(GameObject go)
            {
                var parts = new List<string>();
                foreach (var t in go.GetComponentsInChildren<Transform>(true))
                {
                    var types = new List<string>();
                    foreach (var c in t.GetComponents<Component>()) if (c != null && !(c is Transform)) types.Add(c.GetType().Name);
                    parts.Add(types.Count > 0 ? $"'{t.name}' ({string.Join(", ", types)})" : $"'{t.name}'");
                }
                return string.Join(" > ", parts);
            }
        }
    }
}
