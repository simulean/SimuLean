using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The three pages of the Models tab. <b>My models</b>: the project's models (<see cref="SimuLeanModels"/>: thumbnail, name,
    /// description, last modified, recent first) with New, Open file, Open, Duplicate, Export, Rename, Card and Delete (to the trash, after a
    /// confirmation), those made in a tutorial folded at the end. <b>Tutorials</b>, by level. <b>Examples</b>, which open as a copy
    /// (the first time a new model, then "Open my copy" or "New copy"). The search looks in the page in sight and counts what the
    /// others have. Everything that opens a scene asks first about unsaved changes (Unity's save prompt).
    /// </summary>
    public partial class SimuLeanWindow
    {
        private enum ModelEdit { None, New, Duplicate, Rename }

        private string modelsSearch = "";
        private ModelEdit modelEdit;
        private SimuLeanModels.Model modelEditTarget;
        private string modelEditText = "";
        private List<SimuLeanModels.Model> modelList;
        private List<SimuLeanModels.Example> exampleList;
        private string modelsError;
        internal string ModelsError => modelsError;
        private string modelsFolder, folderProblem;   // the folder, null when it is not usable, and why
        private Vector2 modelsScroll;
        private static GUIStyle modelName, modelNote;

        // the open layout is asked about first: the scene is not saved while it shows one
        internal static bool MayLeaveScene() => LayoutActions.Leave() && EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();

        private void RefreshModels()
        {
            try { modelList = SimuLeanModels.List(); exampleList = SimuLeanModels.ExamplesWithNotInstalled(); modelsError = null; }
            catch (Exception e) { modelList = new List<SimuLeanModels.Model>(); exampleList = new List<SimuLeanModels.Example>(); modelsError = e.Message; }
        }

        private void ReadModelsFolder()
        {
            string problem = null;
            try { modelsFolder = SimuLeanModels.ModelsFolder; } catch (Exception e) { modelsFolder = null; problem = e.Message; }
            if (problem != null) modelsError = problem;
            else if (folderProblem != null) RefreshModels();   // it has been put right
            folderProblem = problem;
        }

        private void OnProjectChanged() { modelList = null; Repaint(); }

        /// <summary>The page shown to who has no last one: their models once they have one of their own, the tutorials until then.</summary>
        internal static string FirstModelsPage(IEnumerable<SimuLeanModels.Model> models) => models.Any(m => !m.FromTutorial) ? "My models" : "Tutorials";

        private void DrawModels(string page)
        {
            if (modelList == null || exampleList == null) RefreshModels();
            // looked at once per drawing: the notice of what is wrong with it is one control more
            if (Event.current.type == EventType.Layout) ReadModelsFolder();
            if (modelName == null)
            {
                modelName = new GUIStyle(EditorStyles.boldLabel) { clipping = TextClipping.Clip };
                modelNote = new GUIStyle(EditorStyles.wordWrappedMiniLabel) { clipping = TextClipping.Clip };
            }
            // what is typed is looked for from the next layout on: the rows may not change between the two
            if (Event.current.type == EventType.Layout) searched = modelsSearch;

            EditorGUILayout.BeginHorizontal();
            if (page == "My models" && GUILayout.Button(new GUIContent("New model", "A new model in its own folder: a scene ready for modelling, saved at once, and its card."),
                                                        EditorStyles.miniButton, GUILayout.Width(80)))
                StartModelEdit(ModelEdit.New, null, SimuLeanModels.FreeName("Model"));
            if (page == "My models" && GUILayout.Button(new GUIContent("Open file…", "Opens a model that somebody sent you (a .simulean file) as a model of your own."),
                                                        EditorStyles.miniButton, GUILayout.Width(74)))
                EditorApplication.delayCall += OpenModelFile;
            modelsSearch = EditorGUILayout.TextField(modelsSearch, EditorStyles.toolbarSearchField);
            if (GUILayout.Button("✕", EditorStyles.miniButton, GUILayout.Width(22))) { modelsSearch = ""; GUI.FocusControl(null); }
            if (GUILayout.Button(new GUIContent("↻", "Read the models folder again."), EditorStyles.miniButton, GUILayout.Width(22))) RefreshModels();
            if (page == "Examples") DrawFoldAll();
            EditorGUILayout.EndHorizontal();
            DrawFoundElsewhere(page);
            if (modelsError != null) EditorGUILayout.HelpBox(modelsError, MessageType.Warning);
            switch (page)
            {
                case "My models": DrawMyModels(); break;
                case "Tutorials": DrawTutorials(); break;
                default: DrawExamples(); break;
            }
        }

        private void DrawMyModels()
        {
            EditorGUILayout.LabelField(modelsFolder != null ? $"Models folder: {modelsFolder} (Settings ▸ Models)" : "Models folder: not usable", EditorStyles.miniLabel);
            if (modelEdit == ModelEdit.New) DrawModelNameField(null);

            modelsScroll = EditorGUILayout.BeginScrollView(modelsScroll);
            string active = EditorSceneManager.GetActiveScene().path;
            var found = modelList.Where(m => Has(searched, m)).ToList();
            SimuLeanModels.Model act = null; string action = null;
            void Row(SimuLeanModels.Model m)
            {
                string a = DrawModelRow(m, m.ScenePath == active);
                if (a != null) { act = m; action = a; }
            }
            if (modelList.All(m => m.FromTutorial))
                EditorGUILayout.LabelField("None yet: make one with New model, or open an example (it opens as your own copy).", EditorStyles.wordWrappedMiniLabel);
            else if (found.Count == 0) DrawNoneFound();
            foreach (var m in found.Where(m => !m.FromTutorial)) Row(m);

            var fromTutorials = found.Where(m => m.FromTutorial).ToList();
            // a name being asked for is asked in its model's row
            bool asked = (modelEdit == ModelEdit.Rename || modelEdit == ModelEdit.Duplicate) && modelEditTarget != null && modelEditTarget.FromTutorial;
            if (fromTutorials.Count > 0 && Fold("Models.FromTutorials", "From tutorials", GroupColor("Presets"), fromTutorials.Count.ToString(), open: false, found: Searching || asked))
                foreach (var m in fromTutorials) Row(m);
            EditorGUILayout.EndScrollView();
            if (action != null) RunModelAction(act, action);
        }

        private void DrawTutorials()
        {
            DrawTourOffer();
            EditorGUILayout.LabelField($"{GuidedTour.All.Count(t => t.Finished)} of {GuidedTour.All.Count} done. A card in the scene says what to do, step by step.", EditorStyles.wordWrappedMiniLabel);
            modelsScroll = EditorGUILayout.BeginScrollView(modelsScroll);
            var found = GuidedTour.All.Where(t => Has(searched, t)).ToList();
            if (found.Count == 0) DrawNoneFound(); else DrawTours(found);
            EditorGUILayout.EndScrollView();
        }

        private void DrawExamples()
        {
            EditorGUILayout.LabelField("An example opens as a copy of your own, which is kept in My models.", EditorStyles.wordWrappedMiniLabel);
            modelsScroll = EditorGUILayout.BeginScrollView(modelsScroll);
            var found = exampleList.Where(e => Has(searched, e)).ToList();
            if (found.Count == 0) DrawNoneFound();
            // a group is there only when it has something: the scenes of tests are not in what is published
            foreach (var group in found.GroupBy(e => e.Category))
            {
                if (!Fold("Models.Examples." + group.Key, HeadingOf(group.Key), GroupColor("Presets"), group.Count().ToString(), open: group.Key != TestScenes, found: Searching)) continue;
                if (group.Key == "Showcases" && group.Any(e => e.MissingPacks.Count > 0)
                    && GUILayout.Button(new GUIContent("Choose showcases…", "Tick the showcases you want to see: the packs they need are installed together."),
                                        EditorStyles.miniButton, GUILayout.Width(130))) ShowcasePicker.Open();
                foreach (var e in group) DrawExampleRow(e);
            }
            EditorGUILayout.EndScrollView();
        }

        private const string TestScenes = "Tests";
        private static string HeadingOf(string category) => category == "Packs" ? "Examples of the packs" : category == TestScenes ? "Scenes of tests" : category;

        // ── the search ───────────────────────────────────────────────────────

        private string searched = "";   // what the rows are drawn for
        private bool Searching => !string.IsNullOrEmpty(searched);

        private static bool Has(string text, params string[] where) => string.IsNullOrEmpty(text) || where.Any(s => (s ?? "").IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0);
        private static bool Has(string text, SimuLeanModels.Model m) => Has(text, m.DisplayName, m.Name, m.Description);
        private static bool Has(string text, Tour t) => Has(text, t.Title, t.Learn);
        private static bool Has(string text, SimuLeanModels.Example e) => Has(text, e.Name, HeadingOf(e.Category), e.DisplayName);

        /// <summary>The other pages of the Models tab that have a text, with how many of what they list.</summary>
        internal static List<(string page, int count)> FoundElsewhere(string page, string text, IEnumerable<SimuLeanModels.Model> models, IEnumerable<SimuLeanModels.Example> examples)
            => string.IsNullOrEmpty(text) ? new List<(string, int)>()
                : new[] { ("My models", models.Count(m => Has(text, m))), ("Tutorials", GuidedTour.All.Count(t => Has(text, t))), ("Examples", examples.Count(e => Has(text, e))) }
                    .Where(p => p.Item1 != page && p.Item2 > 0).ToList();

        private void DrawFoundElsewhere(string page)
        {
            var others = FoundElsewhere(page, searched, modelList, exampleList);
            if (others.Count == 0) return;
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("Also found:", EditorStyles.miniLabel);
            foreach (var (other, count) in others)
                if (GUILayout.Button(new GUIContent($"{count} in {other}", "Goes there, with the same search."), EditorStyles.miniButton)) GoTo(other);
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
        }

        private void DrawNoneFound() => EditorGUILayout.LabelField($"Nothing here has “{searched}”.", EditorStyles.wordWrappedMiniLabel);

        // ── the copy of an example ───────────────────────────────────────────

        private string copyOpened, modelToShow;   // the scenes of the copy that is told of, and of the model to bring into sight
        private bool copyLaidOut;

        /// <summary>Says that what is open is the person's copy, and where it is kept: the page of the examples does not change.</summary>
        internal void SayCopyOpened(SimuLeanModels.Model copy) { copyOpened = copy.ScenePath; Repaint(); }
        internal string CopyTold => copyOpened;

        private void DrawCopyOpened()
        {
            if (Event.current.type == EventType.Layout) copyLaidOut = copyOpened != null && EditorSceneManager.GetActiveScene().path == copyOpened;
            if (!copyLaidOut || copyOpened == null) return;
            EditorGUILayout.HelpBox($"This is your own copy, {System.IO.Path.GetFileNameWithoutExtension(copyOpened)}: change what you like.", MessageType.Info);
            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            bool show = GUILayout.Button("Show it in My models", EditorStyles.miniButton), close = GUILayout.Button("Close", EditorStyles.miniButton);
            EditorGUILayout.EndHorizontal();
            if (show) { ShowModel(copyOpened); GUIUtility.ExitGUI(); }
            if (close) copyOpened = null;
        }

        /// <summary>The page of the person's models, with one of them in sight.</summary>
        internal void ShowModel(string scenePath)
        {
            GoToModels("My models");
            modelToShow = scenePath;
            Repaint();
        }

        /// <summary>One model: thumbnail, name, description, date and its buttons; returns the action clicked, else null.</summary>
        private string DrawModelRow(SimuLeanModels.Model m, bool isOpen)
        {
            string clicked = null;
            var row = EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
            if (m.ScenePath == modelToShow && Event.current.type == EventType.Repaint) { modelsScroll.y = row.y; modelToShow = null; Repaint(); }
            if (isOpen) EditorGUI.DrawRect(row, new Color(0.24f, 0.48f, 0.9f, 0.18f));
            var thumbRect = GUILayoutUtility.GetRect(96, 54, GUILayout.Width(96), GUILayout.Height(54));
            var thumb = AssetDatabase.LoadAssetAtPath<Texture2D>(m.ThumbnailPath);
            if (thumb != null) GUI.DrawTexture(thumbRect, thumb, ScaleMode.ScaleAndCrop);
            else
            {
                EditorGUI.DrawRect(thumbRect, new Color(0.2f, 0.2f, 0.2f, 0.5f));
                GUI.Label(thumbRect, "no picture\n(saved with the scene)", new GUIStyle(EditorStyles.centeredGreyMiniLabel) { wordWrap = true });
            }
            var any = GUILayout.MinWidth(0);   // a long name does not make the row wider than the window
            EditorGUILayout.BeginVertical(any);
            if (modelEdit == ModelEdit.Rename && modelEditTarget?.Folder == m.Folder) DrawModelNameField(m);
            else GUILayout.Label(new GUIContent(m.DisplayName + (isOpen ? "  (open)" : ""), m.ScenePath), modelName, any);
            if (!string.IsNullOrWhiteSpace(m.Description)) GUILayout.Label(m.Description, modelNote, any);
            string from = string.IsNullOrEmpty(m.CopiedFrom) ? "" : $" · copy of {System.IO.Path.GetFileNameWithoutExtension(m.CopiedFrom)}";
            GUILayout.Label($"modified {m.Modified:yyyy-MM-dd HH:mm}{from}", EditorStyles.miniLabel, any);
            // where there is little room, under the picture too
            bool under = BodyWidth < RowOfButtons;
            if (!under) clicked = ModelButtons(64, 6);
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();
            if (under) clicked = BodyWidth < Narrow ? ModelButtons((BodyWidth - 30) / 3, 3) : ModelButtons((BodyWidth - 30) / 6, 6);
            if (modelEdit == ModelEdit.Duplicate && modelEditTarget?.Folder == m.Folder) DrawModelNameField(m);
            return clicked;
        }

        private const float RowOfButtons = 96 + 6 * 64 + 40;   // the picture and the six buttons beside it

        private static readonly (string action, GUIContent label)[] RowActions =
        {
            ("open", new GUIContent("Open", "Opens the model (asks first about unsaved changes).")),
            ("duplicate", new GUIContent("Duplicate", "A copy of the whole model folder under a new name.")),
            ("export", new GUIContent("Export…", "Saves a copy of the model as one file (.simulean), to send it or to keep it.")),
            ("rename", new GUIContent("Rename", "Renames its folder, scene and card.")),
            ("card", new GUIContent("Card", "Selects the model card: description and the notes for agents (KPIs, parameters, assumptions).")),
            ("delete", new GUIContent("Delete", "Moves the model folder to the trash (after a confirmation).")),
        };

        private static string ModelButtons(float width, int aRow)
        {
            string clicked = null;
            for (int i = 0; i < RowActions.Length; i++)
            {
                int at = i % aRow;
                if (at == 0) EditorGUILayout.BeginHorizontal();
                var style = at == 0 ? EditorStyles.miniButtonLeft : at == aRow - 1 ? EditorStyles.miniButtonRight : EditorStyles.miniButtonMid;
                if (GUILayout.Button(RowActions[i].label, style, GUILayout.Width(width))) clicked = RowActions[i].action;
                if (at < aRow - 1) continue;
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();
            }
            return clicked;
        }

        private void DrawExampleRow(SimuLeanModels.Example e)
        {
            int copies = modelList.Count(m => m.CopiedFrom == e.ScenePath);
            EditorGUILayout.Space(4);
            var r = EditorGUILayout.GetControlRect(false, 24);
            EditorGUI.DrawRect(r, SimuLeanGUI.CardColor);
            // the colour of its pack, with its name where there is room
            string field = e.Field;
            if (field != SimuLeanPacks.Core)
            {
                EditorGUI.DrawRect(new Rect(r.x, r.y, 4, r.height), PackColor(field));
                if (r.width >= 420) GUI.Label(new Rect(r.xMax - 184, r.y + 3, 92, 18), new GUIContent(field, $"An example of the {field} pack."), FieldStyle(field));
            }
            r = new Rect(r.x, r.y + 3, r.width - 4, 18);
            bool noted = copies > 0 && r.width >= 416;   // the copies are told where there is room
            bool tagged = field != SimuLeanPacks.Core && r.width >= 416;
            // an example that lacks a pack is greyed and says which; its button offers the install
            bool lacks = e.MissingPacks.Count > 0;
            using (new EditorGUI.DisabledScope(lacks))
            GUI.Label(new Rect(r.x + 10, r.y, (noted ? r.width * 0.55f : r.width - 100) - (tagged ? 96 : 0), r.height),
                      new GUIContent(e.DisplayName, string.IsNullOrWhiteSpace(e.Description) ? e.ScenePath : e.Description + "\n" + e.ScenePath), modelName);
            GUI.Label(new Rect(r.x + 10 + r.width * 0.55f - (tagged ? 96 : 0), r.y, r.width * 0.45f - 90, r.height),
                      !noted ? "" : copies == 1 ? "you have a copy" : $"you have {copies} copies", EditorStyles.miniLabel);
            if (GUI.Button(new Rect(r.xMax - 80, r.y, 80, r.height),
                           new GUIContent(lacks ? "Install…" : "Open", lacks
                               ? $"Asks first, then installs {PackInstaller.NameWithSize(e.MissingPacks)} and opens your copy of the example."
                               : "Opens your copy of the example (made the first time): the example itself is never edited."), EditorStyles.miniButton))
                OpenExample(e);
            if (lacks)
                GUILayout.Label("Needs " + PackInstaller.NameWithSize(e.MissingPacks) + ".", new GUIStyle(modelNote) { padding = new RectOffset(10, 0, 2, 0) });
            if (!string.IsNullOrWhiteSpace(e.Description))
                GUILayout.Label(e.Description, new GUIStyle(modelNote) { padding = new RectOffset(10, 0, 2, 4) });
        }

        /// <summary>Looks for a text in the page in sight, as when it is typed.</summary>
        internal void SearchModels(string text) => modelsSearch = text;

        private static readonly Dictionary<string, GUIStyle> fieldStyles = new Dictionary<string, GUIStyle>();
        private static GUIStyle FieldStyle(string pack)
        {
            if (!fieldStyles.TryGetValue(pack, out var style) || style == null)
            {
                // lighter on the dark skin and darker on the light one, to be read as text
                var ink = Color.Lerp(PackColor(pack), EditorGUIUtility.isProSkin ? Color.white : Color.black, 0.35f);
                fieldStyles[pack] = style = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight, normal = { textColor = ink } };
            }
            return style;
        }

        private void StartModelEdit(ModelEdit edit, SimuLeanModels.Model target, string text)
        {
            modelEdit = edit;
            modelEditTarget = target;
            modelEditText = text;
            GUI.FocusControl(null);
        }

        /// <summary>The name field of New / Duplicate / Rename with its OK and Cancel.</summary>
        private void DrawModelNameField(SimuLeanModels.Model target)
        {
            EditorGUILayout.BeginHorizontal();
            string label = modelEdit == ModelEdit.New ? "New model" : modelEdit == ModelEdit.Duplicate ? "Copy's name" : "New name";
            GUILayout.Label(label, EditorStyles.miniLabel, GUILayout.Width(72));
            GUI.SetNextControlName("SimuLeanModelName");
            modelEditText = EditorGUILayout.TextField(modelEditText);
            bool enter = Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Return && GUI.GetNameOfFocusedControl() == "SimuLeanModelName";
            bool ok = GUILayout.Button("OK", EditorStyles.miniButtonLeft, GUILayout.Width(32)) || enter;
            if (GUILayout.Button("Cancel", EditorStyles.miniButtonRight, GUILayout.Width(50))) { modelEdit = ModelEdit.None; GUIUtility.ExitGUI(); }
            EditorGUILayout.EndHorizontal();
            if (!ok) return;
            var edit = modelEdit;
            string name = modelEditText;
            modelEdit = ModelEdit.None;
            // after this GUI pass: a new scene must not be opened in the middle of a layout
            EditorApplication.delayCall += () => ApplyModelEdit(edit, target, name);
            GUIUtility.ExitGUI();
        }

        private void ApplyModelEdit(ModelEdit edit, SimuLeanModels.Model target, string name)
        {
            try
            {
                switch (edit)
                {
                    case ModelEdit.New:
                        SimuLeanModels.CheckNewName(name);
                        if (!MayLeaveScene()) return;
                        SimuLeanModels.Create(name, open: true);
                        break;
                    case ModelEdit.Duplicate:
                        SimuLeanModels.Duplicate(target, name);
                        break;
                    case ModelEdit.Rename:
                        SimuLeanModels.Rename(target, name);
                        break;
                }
            }
            catch (Exception e) { told.Say(e.Message, MessageType.Error); StartModelEdit(edit, target, name); }
            RefreshModels();
            Repaint();
        }

        private void RunModelAction(SimuLeanModels.Model m, string action)
        {
            switch (action)
            {
                case "export": EditorApplication.delayCall += () => ExportModelFile(m); return;
                case "duplicate": StartModelEdit(ModelEdit.Duplicate, m, SimuLeanModels.FreeName(m.Name)); return;
                case "rename": StartModelEdit(ModelEdit.Rename, m, m.Name); return;
                case "card":
                    if (m.Card != null) { Selection.activeObject = m.Card; EditorGUIUtility.PingObject(m.Card); }
                    else told.Say($"'{m.Name}' has no model card ({m.CardPath}).", MessageType.Info);
                    return;
            }
            EditorApplication.delayCall += () =>
            {
                try
                {
                    if (action == "open")
                    {
                        // a copy of an example takes its models from the same packs as the example
                        bool go = PackInstaller.OfferForScene(m.DisplayName, SimuLeanModels.MissingPacksOf(m.CopiedFrom), canOpenWithout: true);
                        ExamplesChanged();
                        if (go && MayLeaveScene()) SimuLeanModels.Open(m);
                    }
                    else if (action == "delete")
                    {
                        if (!EditorUtility.DisplayDialog("Delete model", DeleteText(m),
                                                         "Move to trash", "Cancel")) return;
                        if (EditorSceneManager.GetActiveScene().path == m.ScenePath || UnityEngine.SceneManagement.SceneManager.GetSceneByPath(m.ScenePath).IsValid())
                        {
                            if (!MayLeaveScene()) return;
                            EditorSceneManager.OpenScene(SimuLeanTestRunner.NeutralScene, OpenSceneMode.Single);
                        }
                        SimuLeanModels.Delete(m);
                    }
                }
                catch (Exception e) { told.Say(e.Message, MessageType.Error); }
                RefreshModels();
                Repaint();
            };
        }

        /// <summary>The question before a model goes to the trash, with the models that would lose something with it: two that came with
        /// the same script share the one of the first.</summary>
        internal static string DeleteText(SimuLeanModels.Model m)
        {
            string text = $"Move the model '{m.DisplayName}' ({m.Folder}: its scene, card and data) to the trash?";
            var users = SimuLeanModels.UsersOf(m);
            if (users.Count == 0) return text;
            return text + $"\n\n{(users.Count == 1 ? "Another model uses" : "Other models use")} its files, such as a script or a table, and will not work without them:\n{Lines(users)}";
        }

        /// <summary>Packs were installed from another window: what this one shows of them is read again.</summary>
        internal void PacksCame() => ExamplesChanged();

        // packs may have come: their states, previews and the examples are read again
        private void ExamplesChanged()
        {
            packStatus = null;
            previews.Clear();
            RefreshModels();
            Repaint();
        }

        /// <summary>An example opens as a copy: made the first time; then "Open my copy" or "New copy".</summary>
        private void OpenExample(SimuLeanModels.Example e)
        {
            EditorApplication.delayCall += () =>
            {
                try
                {
                    if (!PackInstaller.OfferForScene(e.DisplayName, e.MissingPacks, canOpenWithout: e.InProject)) { ExamplesChanged(); return; }
                    ExamplesChanged();
                    var copies = SimuLeanModels.CopiesOf(e.ScenePath);
                    SimuLeanModels.Model mine = copies.FirstOrDefault();
                    bool newCopy = mine == null;
                    if (!newCopy)
                    {
                        int pick = EditorUtility.DisplayDialogComplex(e.Name,
                            $"You already have a copy of this example: '{mine.DisplayName}' ({mine.Folder}, modified {mine.Modified:yyyy-MM-dd HH:mm}). " +
                            "Open it, or make a new copy of the example?", "Open my copy", "Cancel", "New copy");
                        if (pick == 1) return;
                        newCopy = pick == 2;
                    }
                    if (!MayLeaveScene()) return;
                    if (newCopy) mine = SimuLeanModels.CopyExample(e.ScenePath, null, open: true);
                    else SimuLeanModels.Open(mine);
                    SayCopyOpened(mine);
                }
                catch (Exception x) { told.Say(x.Message, MessageType.Error); }
                RefreshModels();
                Repaint();
            };
        }
    }
}
