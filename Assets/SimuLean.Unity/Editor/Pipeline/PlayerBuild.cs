using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// A Windows standalone player of one scene, from the command line:
    /// <c>Unity.exe -batchmode -quit -buildTarget Win64 -projectPath &lt;project&gt; -executeMethod
    /// SimuLean.Unity.Editor.PlayerBuild.Windows -scene Assets/…/Model.unity -out Builds/Model/Model.exe</c>.
    /// The output belongs outside <c>Assets</c> (<c>Builds/</c> is git-ignored). Exits 0 when the build succeeded, 1 otherwise.
    /// </summary>
    public static class PlayerBuild
    {
        public static void Windows()
        {
            string scene = Argument("-scene");
            string output = Argument("-out");
            if (string.IsNullOrEmpty(scene) || string.IsNullOrEmpty(output))
            {
                Debug.LogError("[SimuLean] PlayerBuild.Windows needs -scene <Assets/…/Name.unity> and -out <folder/Name.exe>.");
                EditorApplication.Exit(1);
                return;
            }
            Debug.Log($"[SimuLean] PlayerBuild: {scene} → {output}");
            int code = Build(scene, output, Argument("-development") != null) ? 0 : 1;
            EditorApplication.Exit(code);
        }

        /// <summary>Builds <paramref name="scene"/> alone as a Windows 64-bit player at <paramref name="output"/>.</summary>
        public static bool Build(string scene, string output, bool development)
        {
            if (!File.Exists(scene)) { Debug.LogError($"[SimuLean] PlayerBuild: no scene at {scene}."); return false; }
            string full = Path.GetFullPath(output);
            if (full.StartsWith(Path.GetFullPath("Assets") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            { Debug.LogError("[SimuLean] PlayerBuild: the output must be outside Assets."); return false; }
            var options = new BuildPlayerOptions
            {
                scenes = new[] { scene },
                locationPathName = full,
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = development ? BuildOptions.Development : BuildOptions.None,
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            var summary = report.summary;
            Debug.Log($"[SimuLean] PlayerBuild: {summary.result}, {summary.totalErrors} error(s), {summary.totalWarnings} warning(s), " +
                      $"{summary.totalSize / (1024 * 1024)} MB, {summary.totalTime.TotalSeconds:0} s → {summary.outputPath}");
            foreach (var message in report.steps.SelectMany(s => s.messages).Where(m => m.type == LogType.Error || m.type == LogType.Exception))
                Debug.LogError("[SimuLean] PlayerBuild error: " + message.content);
            return summary.result == BuildResult.Succeeded;
        }

        internal static string Argument(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            if (i < 0) return null;
            return i + 1 < args.Length && !args[i + 1].StartsWith("-") ? args[i + 1] : "";
        }
    }
}
