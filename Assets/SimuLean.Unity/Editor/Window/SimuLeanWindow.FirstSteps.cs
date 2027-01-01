using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>What to do when the open scene has no model: the ways to start, at the top of the Model tab. They act
    /// through the pages of the Models tab, so the questions about unsaved changes and missing packs are the same.</summary>
    public partial class SimuLeanWindow
    {
        private void DrawFirstSteps()
        {
            if (EditorApplication.isPlaying || InScenes<SElement>().Any()) return;
            if (modelList == null || exampleList == null) RefreshModels();
            string open = EditorSceneManager.GetActiveScene().path;
            var last = modelList.FirstOrDefault(m => m.ScenePath != open);   // the most recent first
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            GUILayout.Label("This scene has no elements yet", EditorStyles.boldLabel);
            GUILayout.Label("Drag elements from the Library into the Scene view, or:", EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button(new GUIContent("New model…", "A model in its own folder, with a scene ready for modelling.")))
                NewModel();
            if (GUILayout.Button(new GUIContent("Open an example…", "The examples open as a copy of your own."))) GoToModels("Examples");
            if (EditorGUILayout.DropdownButton(new GUIContent("Follow a tutorial…", "Makes a model with you, step by step: about ten minutes each."), FocusType.Keyboard, GUI.skin.button)) ChooseTour();
            if (last != null && GUILayout.Button(new GUIContent($"Go on with {last.DisplayName}", $"Modified {last.Modified:yyyy-MM-dd HH:mm}: {last.ScenePath}")))
                RunModelAction(last, "open");
            EditorGUILayout.EndVertical();
        }

        private static void ChooseTour()
        {
            var menu = new GenericMenu();
            foreach (var level in GuidedTour.All.GroupBy(t => t.Level))
            {
                menu.AddDisabledItem(new GUIContent(level.Key.ToString()));
                foreach (var tour in level) menu.AddItem(new GUIContent($"{tour.Title}  ({tour.Progress})"), tour.Finished, () => GuidedTour.Start(tour));
                menu.AddSeparator("");
            }
            foreach (var tour in GuidedTour.All.Where(t => !t.LacksPack)) menu.AddItem(new GUIContent("See One Finished/" + tour.Title), false, () => GuidedTour.SeeFinished(tour));
            menu.ShowAsContext();
        }

        [MenuItem(SimuLeanMenu.Root + "New Model…", true)]
        private static bool CanMakeOne() => SimuLeanMenu.CanEdit;

        [MenuItem(SimuLeanMenu.Root + "New Model…", priority = SimuLeanMenu.Scene - 3)]
        private static void NewModelFromMenu() { Open(); GetWindow<SimuLeanWindow>().NewModel(); }

        private void NewModel()
        {
            GoToModels("My models");
            StartModelEdit(ModelEdit.New, null, SimuLeanModels.FreeName("Model"));
        }

        private void GoToModels(string page)
        {
            Take(TabIndex(page));
            modelsSearch = "";
            modelsScroll = Vector2.zero;
        }
    }
}
