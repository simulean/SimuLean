using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>What the tutorials (<see cref="GuidedTour"/>) need of the window.</summary>
    public partial class SimuLeanWindow
    {
        private static SimuLeanWindow Opened => UnityEngine.Resources.FindObjectsOfTypeAll<SimuLeanWindow>().FirstOrDefault();

        internal static bool IsDocked => Opened is SimuLeanWindow w && w.docked;
        internal static bool IsShowing(string name) => Opened is SimuLeanWindow w && Tabs[Mathf.Clamp(w.tab, 0, Tabs.Length - 1)] == name;

        /// <summary>The name, for a frame, of the button of a page: a section and a page of it may share theirs.</summary>
        internal static string PageMark(string page) => "Page/" + PageName(page);

        /// <summary>The next control to press on the way to one of a page: its section, the page, the control.</summary>
        internal static string WayTo(string page, string control)
        {
            if (IsShowing(page)) return control;
            var section = Sections.First(s => s.tabs.Contains(page));
            return section.tabs.Any(IsShowing) ? PageMark(page) : section.name.text;
        }

        /// <summary>The Library with its elements in sight: their sections open and no search.</summary>
        internal static void ShowElements() => ShowLibrary(false, SimuLeanRoles.Arrivals, SimuLeanRoles.Queues, SimuLeanRoles.Stations);
        internal static void ShowResources() => ShowLibrary(false, SimuLeanRoles.Resources);
        internal static void ShowLists() => ShowLibrary(true, SimuLeanToolCategories.Lists);
        internal static void ShowData() => ShowLibrary(true, SimuLeanToolCategories.Data);
        internal static void ShowDowntimes() => ShowLibrary(true, SimuLeanToolCategories.Downtime);

        /// <summary>The Library with one entry in sight, also when it is a variant that its section folds away. Of a pack that is hidden, the search says so, with its switch.</summary>
        internal static void ShowEntry(string name)
        {
            ShowLibrary(false);
            var w = Opened;
            w.search = name;
            SessionState.SetString(EntryKey, name);
            w.Repaint();
        }

        /// <summary>The layouts of the scene in sight, at the top of the Model tab.</summary>
        internal static void ShowLayouts()
        {
            EditorPrefs.SetBool(PrefLayouts, true);
            Open(TabIndex("Model"));
            var w = Opened;
            w.search = "";
            w.scroll = Vector2.zero;
            w.Repaint();
        }

        /// <summary>The name, for a frame, of a button of the layouts: of a row, the one of <paramref name="layout"/> (<see cref="LayoutFiles.BaseName"/> for the base).</summary>
        internal static string LayoutMark(string button, string layout = null) => layout == null ? "Layouts/" + button : $"Layouts/{layout}/{button}";

        private const string EntryKey = "SimuLean.Tour.Entry";

        /// <summary>Takes away the search that <see cref="ShowEntry"/> left, unless the person has written another.</summary>
        internal static void ForgetEntry()
        {
            if (Opened is SimuLeanWindow w && w.search.Length > 0 && w.search == SessionState.GetString(EntryKey, "")) { w.search = ""; w.Repaint(); }
            SessionState.EraseString(EntryKey);
        }

        private static void ShowLibrary(bool tools, params string[] roles)
        {
            EditorPrefs.SetBool(PrefLibraryTools, tools);
            foreach (string role in roles) EditorPrefs.SetBool(PrefFold + "Library." + (tools ? "Tools." + SimuLeanRoles.Heading(role) : role), true);
            Open(TabIndex("Library"));
            var w = Opened;
            w.search = "";
            if (tools) w.toolsScroll = Vector2.zero; else w.elementsScroll = Vector2.zero;
            w.Repaint();
        }

        /// <summary>Places the Library's entry of that name, as a drag of its tile does.</summary>
        internal static GameObject PlaceFromLibrary(string name, Vector3 position, string pack = SimuLeanPacks.Core)
        {
            var open = Opened;
            var w = open != null ? open : CreateInstance<SimuLeanWindow>();
            try
            {
                if (w.entries == null) w.BuildRegistry();
                var entry = w.entries.Where(e => e.Name == name && e.Pack == pack).OrderBy(e => e.IsTool).FirstOrDefault();
                return entry != null ? Place(entry, position) : throw new System.ArgumentException($"The Library has no '{name}'.");
            }
            finally { if (open == null) DestroyImmediate(w); }
        }

        // the offer, where a person who has not taken any starts
        private const string PrefTourRefused = "SimuLean.Tour.Refused";
        private void DrawTourOffer()
        {
            if (GuidedTour.Current != null || GuidedTour.All.Any(t => t.EverStarted) || EditorPrefs.GetBool(PrefTourRefused, false) || EditorApplication.isPlaying) return;
            var first = GuidedTour.All[0];
            EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
            GUILayout.Label("New here? A tutorial makes a first model with you, in about ten minutes.", EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button("Start", EditorStyles.miniButton, GUILayout.Width(44))) Later(GuidedTour.Repeat, first);
            if (GUILayout.Button(new GUIContent("✕", "SimuLean ▸ Tutorials is always there."), EditorStyles.miniButton, GUILayout.Width(22))) { EditorPrefs.SetBool(PrefTourRefused, true); GUIUtility.ExitGUI(); }
            EditorGUILayout.EndHorizontal();
        }

        // after the window has been drawn: it may ask, and opens another scene
        private static void Later(System.Action<Tour> what, Tour tour)
        {
            EditorApplication.delayCall += () => what(tour);
            GUIUtility.ExitGUI();
        }

        /// <summary>The tutorials by level, a row each: whether it is done, what is learnt, and the buttons to follow it and to see its finished model.</summary>
        private void DrawTours(IEnumerable<Tour> tours)
        {
            foreach (var level in tours.GroupBy(t => t.Level))
            {
                EditorGUILayout.Space(6);
                GUILayout.Label(level.Key.ToString(), EditorStyles.miniBoldLabel);
                foreach (var tour in level) DrawTourRow(tour);
            }
        }

        /// <summary>The buttons of a tutorial's row, with what each does: to begin it or go on, once more in a new model, and to see its finished model.</summary>
        internal static List<(string name, string about, System.Action<Tour> does)> TourButtons(Tour tour)
        {
            if (tour.LacksPack) return new List<(string, string, System.Action<Tour>)> { ("Install…", $"Asks first, then installs {PackInstaller.NameWithSize(new[] { tour.Pack })} and starts.", GuidedTour.Repeat) };
            const string Anew = "From the first step, in a new model of your own. The one you made before stays as it is.";
            var all = new List<(string, string, System.Action<Tour>)>();
            if (tour.Unfinished) all.Add(("Go on", "In your model, from the step where you left it.", GuidedTour.GoOn));
            if (tour.Unfinished || tour.Finished) all.Add(("Repeat", Anew, GuidedTour.Repeat));
            else all.Add(("Start", "You make the model, in one of your own, and a card says how.", GuidedTour.Repeat));
            all.Add(("See it finished", "Opens the model that the tutorial ends with, as one of your own. Your progress stays as it is.", GuidedTour.SeeFinished));
            return all;
        }

        private static float TourButtonWidth(string name) => name == "See it finished" ? 92 : name == "Install…" ? 74 : 54;

        private void DrawTourRow(Tour tour)
        {
            var buttons = TourButtons(tour);
            // as wide in every row, so that the names stand in line; where there is little, the buttons go under the name
            const float Buttons = 54 + 54 + 92;
            bool under = BodyWidth < Narrow;
            var r = EditorGUILayout.GetControlRect(false, under ? 46 : 24);
            EditorGUI.DrawRect(r, SimuLeanGUI.CardColor);
            r = new Rect(r.x, r.y + 3, r.width - 4, 18);
            float names = r.width - (under ? 0 : Buttons) - 18, progress = Mathf.Min(names * 0.34f, 84);
            using (new EditorGUI.DisabledScope(tour.LacksPack))
                GUI.Label(new Rect(r.x + 10, r.y, names - progress, r.height), new GUIContent((tour.Finished ? "✓ " : "") + tour.Title, tour.Learn), modelName);
            GUI.Label(new Rect(r.x + 10 + names - progress, r.y, progress, r.height), tour.Progress, EditorStyles.miniLabel);
            float x = r.xMax - buttons.Sum(b => TourButtonWidth(b.name));
            using (new EditorGUI.DisabledScope(EditorApplication.isPlaying))
                for (int i = 0; i < buttons.Count; i++)
                {
                    var (name, about, does) = buttons[i];
                    var at = new Rect(x, under ? r.y + 22 : r.y, TourButtonWidth(name), r.height);
                    x = at.xMax;
                    var style = buttons.Count == 1 ? EditorStyles.miniButton : i == 0 ? EditorStyles.miniButtonLeft : i == buttons.Count - 1 ? EditorStyles.miniButtonRight : EditorStyles.miniButtonMid;
                    if (GUI.Button(at, new GUIContent(name, about), style)) Later(does, tour);
                }
            if (tour.LacksPack) GUILayout.Label("Needs " + PackInstaller.NameWithSize(new[] { tour.Pack }) + ".", new GUIStyle(modelNote) { padding = new RectOffset(10, 0, 2, 0) });
            GUILayout.Label(tour.Learn, new GUIStyle(modelNote) { padding = new RectOffset(10, 0, 2, 4) });
        }
    }
}
