using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Which showcases to see: the user ticks scenes and the window works out the packs they need, counts each pack once
    /// and installs them together, then says how each one ended. The scenes themselves are one small pack; the
    /// models they use are in the sector packs. Nothing is downloaded before <i>Install</i> is clicked.
    /// </summary>
    public sealed class ShowcasePicker : EditorWindow
    {
        /// <summary>One showcase and the packs it takes content from that are not installed.</summary>
        public sealed class Row
        {
            public string Name, ScenePath;
            /// <summary>The other packs its models come from, installed or not.</summary>
            public List<string> Needs = new List<string>();
            /// <summary>The packs to install to see it whole (the showcases' own included).</summary>
            public List<string> Missing = new List<string>();
        }

        /// <summary>The showcases, those that need the least first.</summary>
        public static List<Row> Rows()
            => PackContents.ScenesOf(SimuLeanPacks.Showcases).Select(p =>
            {
                var packs = PackContents.PacksOfScene(p);
                return new Row
                {
                    Name = System.IO.Path.GetFileNameWithoutExtension(p).Replace('_', ' '), ScenePath = p,
                    Needs = packs.Skip(1).ToList(), Missing = packs.Where(k => !LibraryModels.IsInstalled(k)).ToList(),
                };
            }).OrderBy(r => r.Needs.Count).ThenBy(r => r.Name, System.StringComparer.Ordinal).ToList();

        /// <summary>The packs to install for the ticked showcases: each once, the showcases' own first.</summary>
        public static List<string> PacksFor(IEnumerable<Row> rows, ICollection<string> ticked)
            => rows.Where(r => ticked.Contains(r.ScenePath)).SelectMany(r => r.Missing).Distinct()
                   .OrderBy(p => p == SimuLeanPacks.Showcases ? 0 : 1).ThenBy(p => p, System.StringComparer.Ordinal).ToList();

        // kept across the script reload that follows an install (the preset menu is rebuilt): the report stays on screen
        [SerializeField] private List<string> ticked = new List<string>();
        [SerializeField] private List<PackInstaller.Outcome> report = new List<PackInstaller.Outcome>();
        [SerializeField] private bool started;
        private List<Row> rows;
        private Vector2 scroll;

        public static void Open()
        {
            var w = GetWindow<ShowcasePicker>(true, "SimuLean — choose showcases", true);
            w.minSize = new Vector2(520, 330);
            w.report.Clear();
            w.rows = Rows();
            // what needs no other pack is a good first look; the rest is the user's choice
            w.ticked = w.rows.Where(r => r.Missing.Count > 0 && r.Needs.Count == 0).Select(r => r.ScenePath).ToList();
            w.started = true;
        }

        private void OnFocus() { rows = null; }

        private void OnGUI()
        {
            if (!started) { Close(); return; }
            if (rows == null) rows = Rows();
            EditorGUILayout.LabelField("Tick the showcases you want to see. The 3D models they use are in the sector packs: a pack is " +
                                       "downloaded once, whatever number of showcases uses it.", EditorStyles.wordWrappedLabel);
            EditorGUILayout.Space(4);
            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (var r in rows) DrawRow(r);
            EditorGUILayout.EndScrollView();
            if (report.Count > 0) DrawReport();
            DrawFooter(PacksFor(rows, ticked));
        }

        private void DrawRow(Row r)
        {
            bool installed = r.Missing.Count == 0;
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(installed))
            {
                bool on = installed || ticked.Contains(r.ScenePath);
                bool now = EditorGUILayout.ToggleLeft(r.Name, on, GUILayout.Width(210));
                if (!installed && now != on) { if (now) ticked.Add(r.ScenePath); else ticked.Remove(r.ScenePath); }
            }
            var models = r.Missing.Where(p => p != SimuLeanPacks.Showcases).ToList();
            GUILayout.Label(r.Needs.Count == 0 ? "no other pack" : "needs " + string.Join(", ", r.Needs), EditorStyles.miniLabel, GUILayout.Width(150));
            GUILayout.Label(installed ? "installed" : models.Count == 0 ? "–" : PackInstaller.Megabytes(PackInstaller.DownloadOf(models)), EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();
        }

        private void DrawReport()
        {
            bool good = report.All(o => o.Installed);
            EditorGUILayout.HelpBox(string.Join("\n", report.Select(o => o.Line)) +
                                    (good ? "\n\nOpen the showcases from the SimuLean window ▸ Models ▸ Examples."
                                          : "\n\nA pack that failed left the project as it was: try again, or see the reason above."),
                                    good ? MessageType.Info : MessageType.Warning);
        }

        private void DrawFooter(List<string> packs)
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(packs.Count == 0 ? "Nothing to download"
                : $"{packs.Count} pack{(packs.Count == 1 ? "" : "s")} · {PackInstaller.Megabytes(PackInstaller.DownloadOf(packs))}  ({string.Join(", ", packs)})",
                EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Close", GUILayout.Width(70))) { Close(); GUIUtility.ExitGUI(); }
            var table = PackRelease.Read();
            bool listed = packs.All(p => PackRelease.Of(table, p, PackRelease.Version) != null);
            using (new EditorGUI.DisabledScope(packs.Count == 0 || !listed || EditorApplication.isPlayingOrWillChangePlaymode))
                if (GUILayout.Button(new GUIContent("Install", listed ? $"Downloads them from the SimuLean {PackRelease.Version} release, checks and installs them."
                                                                       : $"This SimuLean ({PackRelease.Version}) lists no archive for a pack: packs are installed from a release."),
                                     GUILayout.Width(90)))
                    EditorApplication.delayCall += () =>
                    {
                        report = PackInstaller.InstallAll(packs);
                        rows = Rows();
                        ticked.RemoveAll(p => rows.Any(r => r.ScenePath == p && r.Missing.Count == 0));
                        Repaint();
                        foreach (var w in UnityEngine.Resources.FindObjectsOfTypeAll<SimuLeanWindow>()) w.PacksCame();
                    };
            EditorGUILayout.EndHorizontal();
        }
    }
}
