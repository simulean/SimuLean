using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>What the guided tour (<see cref="GuidedTour"/>) needs of the window.</summary>
    public partial class SimuLeanWindow
    {
        private static SimuLeanWindow Opened => UnityEngine.Resources.FindObjectsOfTypeAll<SimuLeanWindow>().FirstOrDefault();

        internal static bool IsDocked => Opened is SimuLeanWindow w && w.docked;
        internal static bool IsShowing(string name) => Opened is SimuLeanWindow w && Tabs[Mathf.Clamp(w.tab, 0, Tabs.Length - 1)] == name;

        /// <summary>The Library with its elements in sight: their sections open and no search.</summary>
        internal static void ShowElements()
        {
            EditorPrefs.SetBool(PrefLibraryTools, false);
            foreach (string role in new[] { SimuLeanRoles.Arrivals, SimuLeanRoles.Queues, SimuLeanRoles.Stations }) EditorPrefs.SetBool(PrefFold + "Library." + role, true);
            Open(TabIndex("Library"));
            var w = Opened;
            w.search = "";
            w.elementsScroll = Vector2.zero;
            w.Repaint();
        }

        /// <summary>Places the Library's entry of that name, as a drag of its tile does.</summary>
        internal static GameObject PlaceFromLibrary(string name, Vector3 position)
        {
            var open = Opened;
            var w = open != null ? open : CreateInstance<SimuLeanWindow>();
            try
            {
                if (w.entries == null) w.BuildRegistry();
                var entry = w.entries.FirstOrDefault(e => !e.IsTool && e.Name == name && e.Pack == SimuLeanPacks.Core);
                return entry != null ? Place(entry, position) : throw new System.ArgumentException($"The Library has no '{name}'.");
            }
            finally { if (open == null) DestroyImmediate(w); }
        }

        // the offer, where a person who has not taken it starts
        private const string PrefTourRefused = "SimuLean.Tour.Refused";
        private void DrawTourOffer()
        {
            if (GuidedTour.Active || GuidedTour.EverStarted || EditorPrefs.GetBool(PrefTourRefused, false) || EditorApplication.isPlaying) return;
            EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
            GUILayout.Label("New here? A guided tour makes a first model with you, in about ten minutes.", EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button("Start", EditorStyles.miniButton, GUILayout.Width(44))) { EditorApplication.delayCall += GuidedTour.Start; GUIUtility.ExitGUI(); }
            if (GUILayout.Button(new GUIContent("✕", "SimuLean ▸ Guided Tour is always there."), EditorStyles.miniButton, GUILayout.Width(22))) { EditorPrefs.SetBool(PrefTourRefused, true); GUIUtility.ExitGUI(); }
            EditorGUILayout.EndHorizontal();
        }
    }
}
