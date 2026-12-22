using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// One line on the runner — ready, being got (how far), or missing with the button that gets it — at the foot of the
    /// Experimenter's and the Optimizer's inspectors and in the Settings tab. A study starts the same download by
    /// itself on its first use; the button is for having it before, so that the first study is as fast as the next ones.
    /// </summary>
    public static class RunnerGUI
    {
        private const string About = "The runner runs experiments, studies and optimisations on .NET outside the editor, about 10x faster " +
                                     "per run. Without it they run in the editor, with the same results.";

        private static bool watching;
        private static double nextLook;

        /// <summary>True while a state ends by itself: what the line says is then drawn again without the user's help.</summary>
        internal static bool Settles(ExternalRunner.RunnerState s)
            => s == ExternalRunner.RunnerState.Preparing || s == ExternalRunner.RunnerState.Checking;

        // from a line drawn in a passing state until the state has settled, whoever draws it: the last repaint shows the end
        private static void Watch()
        {
            if (EditorApplication.timeSinceStartup < nextLook) return;
            nextLook = EditorApplication.timeSinceStartup + 0.25;
            if (!Settles(ExternalRunner.State(out _)))
            {
                EditorApplication.update -= Watch;
                watching = false;
            }
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        /// <summary>What the line says in a state, and its button (null = none).</summary>
        internal static string Text(ExternalRunner.RunnerState state, string failure, string progress, out string button)
        {
            button = null;
            string failed = string.IsNullOrEmpty(failure) ? "" : " — the last attempt failed";
            switch (state)
            {
                case ExternalRunner.RunnerState.Checking: return "checking…";
                case ExternalRunner.RunnerState.Ready: return "ready: studies run outside the editor";
                case ExternalRunner.RunnerState.Preparing: return progress ?? "being prepared";
                case ExternalRunner.RunnerState.CanDownload: button = "Download"; return "not installed: studies run in the editor" + failed;
                case ExternalRunner.RunnerState.CanBuild: button = "Build"; return "not built for this engine version: studies run in the editor" + failed;
                case ExternalRunner.RunnerState.Off: return "off (Settings ▸ Run outside the editor): studies run in the editor";
                default: return "none for this engine version: studies run in the editor";
            }
        }

        /// <summary>Draws the line.</summary>
        public static void Line()
        {
            var state = ExternalRunner.State(out string failure);
            if (Settles(state) && !watching) { watching = true; EditorApplication.update += Watch; }
            string progress = null;
            if (ExternalRunner.Preparing(out string what, out long done, out long total))
                progress = total > 0 ? $"{what} — {PackInstaller.Megabytes(done)} of {PackInstaller.Megabytes(total)}" : what + "…";
            Draw(state, failure, progress);
        }

        internal static void Draw(ExternalRunner.RunnerState state, string failure, string progress)
        {
            string text = Text(state, failure, progress, out string button);
            // the state may change between a window's layout and its repaint: the line has the same controls in every state,
            // the button's place included
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(new GUIContent("Runner", About), new GUIContent(text, failure ?? About), EditorStyles.wordWrappedMiniLabel);
            var place = GUILayoutUtility.GetRect(74, EditorGUIUtility.singleLineHeight, GUILayout.Width(74));
            if (button != null && GUI.Button(place, new GUIContent(button, button == "Download"
                    ? $"Downloads the runner of SimuLean {RunnerRelease.Version} for this machine from the release (about 40 MB), once."
                    : "Builds the runner from the project's sources with the .NET 10 SDK, in the background."),
                    EditorStyles.miniButton))
                ExternalRunner.Obtain();
            EditorGUILayout.EndHorizontal();
        }
    }
}
