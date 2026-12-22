using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Shows the runner's background download or build (<see cref="ExternalRunner.Preparing"/>) as a task of the editor's
    /// own progress list (the status bar's indicator, <i>Window ▸ General ▸ Progress</i>), and says how it ended in the
    /// Scene view. The study that started it runs in the editor meanwhile, so nothing here is modal.
    /// </summary>
    [InitializeOnLoad]
    internal static class RunnerProgress
    {
        const string Title = "SimuLean runner";
        static int task = -1;
        static string shown;
        static bool measured;

        static RunnerProgress() { EditorApplication.update += Tick; }

        static void Tick()
        {
            if (ExternalRunner.Preparing(out string what, out long done, out long total))
            {
                // a step of known length and one of unknown length are two tasks: the list fixes the kind when it starts
                if (task < 0 || !Progress.Exists(task) || what != shown || measured != total > 0)
                {
                    Close(Progress.Status.Succeeded);
                    shown = what;
                    measured = total > 0;
                    task = Progress.Start(Title, what, measured ? Progress.Options.None : Progress.Options.Indefinite);
                }
                if (measured)
                    Progress.Report(task, Mathf.Clamp01(done / (float)total), $"{what} — {Megabytes(done)} of {Megabytes(total)}");
            }
            if (!ExternalRunner.TakeOutcome(out string message, out bool good))
            {
                // the work stopped without an outcome: its task does not stay as running
                if (what == null) Close(Progress.Status.Failed);
                return;
            }
            Close(good ? Progress.Status.Succeeded : Progress.Status.Failed);
            var view = SceneView.lastActiveSceneView;
            if (view != null) view.ShowNotification(new GUIContent("SimuLean — " + message), 6);
        }

        static void Close(Progress.Status status)
        {
            if (task >= 0 && Progress.Exists(task)) Progress.Finish(task, status);
            task = -1;
        }

        static string Megabytes(long bytes) => (bytes / 1e6).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
    }
}
