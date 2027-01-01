using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// A model as one file (<see cref="ModelFile"/>), from the menu and from <i>My models</i>: what a person is asked and told.
    /// </summary>
    public partial class SimuLeanWindow
    {
        private const string FilesFolderKey = "SimuLean.ModelFiles.Folder", ToldLaterKey = "SimuLean.ModelFiles.Told";

        [MenuItem(SimuLeanMenu.Root + "Open Model File…", true)]
        private static bool CanOpenFile() => SimuLeanMenu.CanEdit;

        [MenuItem(SimuLeanMenu.Root + "Open Model File…", priority = SimuLeanMenu.Scene - 2)]
        private static void OpenFileFromMenu() { Open(); GetWindow<SimuLeanWindow>().OpenModelFile(); }

        [MenuItem(SimuLeanMenu.Root + "Export Model…", true)]
        private static bool CanExport() => SimuLeanMenu.CanEdit && SimuLeanModels.ModelOfScene(SceneManager.GetActiveScene().path) != null;

        [MenuItem(SimuLeanMenu.Root + "Export Model…", priority = SimuLeanMenu.Scene - 1)]
        private static void ExportFromMenu()
        {
            var model = SimuLeanModels.ModelOfScene(SceneManager.GetActiveScene().path);
            Open();
            GetWindow<SimuLeanWindow>().ExportModelFile(model);
        }

        // where the person keeps these files, not a folder of the project
        private static string FilesFolder
        {
            get
            {
                string last = EditorPrefs.GetString(FilesFolderKey, "");
                return Directory.Exists(last) ? last : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            }
        }

        private bool Editing()
        {
            if (SimuLeanMenu.CanEdit) return true;
            told.Say("Stop Play first.", MessageType.Info);
            return false;
        }

        // ── export ───────────────────────────────────────────────────────────

        private void ExportModelFile(SimuLeanModels.Model model)
        {
            GoToModels("My models");
            told.Clear();
            if (!Editing()) return;
            try
            {
                if (!SavedToExport(model)) return;
                var contents = ModelFile.Look(model);
                if (AboutExport(contents) is string about && !EditorUtility.DisplayDialog("Export model", about, "Export…", "Cancel")) return;
                string file = EditorUtility.SaveFilePanel("Export model", FilesFolder, model.Name, ModelFile.Extension);
                if (string.IsNullOrEmpty(file)) return;
                EditorPrefs.SetString(FilesFolderKey, Path.GetDirectoryName(file));
                EditorUtility.DisplayProgressBar("Export model", Path.GetFileName(file), 0.5f);
                try { ModelFile.Export(contents, file); } finally { EditorUtility.ClearProgressBar(); }
                told.Say(ExportedText(contents, file), MessageType.Info, file);
                EditorUtility.RevealInFinder(file);
            }
            catch (Exception e) { told.Say(e.Message, MessageType.Error); }
            Repaint();
        }

        /// <summary>Offers to save the model when it is open with changes; false: the person stays.</summary>
        private static bool SavedToExport(SimuLeanModels.Model model)
        {
            var scene = SceneManager.GetSceneByPath(model.ScenePath);
            if (!scene.IsValid() || !scene.isLoaded) return true;
            // a scene is not saved while it shows a layout; the layouts themselves go in the file
            if (LayoutReplay.ProtectedScene == model.ScenePath && !LayoutActions.Leave()) return false;
            scene = SceneManager.GetSceneByPath(model.ScenePath);
            if (!scene.isDirty) return true;
            int pick = EditorUtility.DisplayDialogComplex("Export model", UnsavedText(model), "Save and export", "Cancel", "Export as last saved");
            if (pick == 1) return false;
            if (pick == 0 && !EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException($"'{model.DisplayName}' could not be saved, and was not exported.");
            return true;
        }

        internal static string UnsavedText(SimuLeanModels.Model model) => $"'{model.DisplayName}' has changes that are not saved. The file takes the model as it was last saved.";

        /// <summary>What to know before a model is exported: what it takes from elsewhere, and what stays. Null when there is nothing to say.</summary>
        internal static string AboutExport(ModelFile.Contents c)
        {
            var parts = new List<string>();
            if (c.Pieces.Count > 0) parts.Add("The file also takes what the model uses from other folders of the project:\n" + Lines(c.Pieces.Keys));
            if (c.Rules.Count > 0) parts.Add("It takes the C# code of its choice rules:\n" + Lines(c.Rules.Select(Path.GetFileName)));
            if (c.LeftOut.Count > 0) parts.Add("These stay out of it, and the model may not run without them:\n" + Lines(c.LeftOut));
            return parts.Count == 0 ? null : string.Join("\n\n", parts);
        }

        internal static string ExportedText(ModelFile.Contents c, string file)
        {
            string text = $"'{c.Model.DisplayName}' was exported to {file.Replace('\\', '/')} ({EditorUtility.FormatBytes(new FileInfo(file).Length)}). " +
                          "The file is a copy: your model stays here, and what you change in it from now on is not in the file.";
            if (c.SavedResults > 0) text += $" Its saved results ({c.SavedResults}) are not in the file.";
            if (c.LeftOut.Count > 0) text += " Not in the file: " + string.Join("; ", c.LeftOut) + ".";
            return text;
        }

        private static string Lines(IEnumerable<string> of)
        {
            var all = of.ToList();
            return string.Join("\n", all.Take(8).Select(s => "  • " + s)) + (all.Count > 8 ? $"\n  … and {all.Count - 8} more" : "");
        }

        // ── open ─────────────────────────────────────────────────────────────

        private void OpenModelFile()
        {
            GoToModels("My models");
            told.Clear();
            if (!Editing()) return;
            string file = EditorUtility.OpenFilePanelWithFilters("Open model file", FilesFolder, new[] { "SimuLean model", ModelFile.Extension });
            if (string.IsNullOrEmpty(file)) return;
            EditorPrefs.SetString(FilesFolderKey, Path.GetDirectoryName(file));
            try
            {
                using (var incoming = ReadFile(file))
                {
                    if (NewerText(incoming) is string newer && !EditorUtility.DisplayDialog("Open model file", newer, "Open anyway", "Cancel")) return;
                    if (!Accepted(CodeText(incoming), DoesText(incoming))) return;
                    if (!PackInstaller.OfferForScene(incoming.Title, incoming.MissingPacks, canOpenWithout: true)) { ExamplesChanged(); return; }
                    if (!MayLeaveScene()) return;
                    var model = ModelFile.Bring(incoming);
                    ExamplesChanged();
                    ShowModel(model.ScenePath);
                    told.Say(ArrivedText(incoming, model), MessageType.Info);
                    // its code is compiled now, and this window starts again after it
                    if (incoming.Code.Count > 0) SessionState.SetString(ToldLaterKey, told.Said.text);
                }
            }
            catch (Exception e) { told.Say(e.Message, MessageType.Error); RefreshModels(); }
            Repaint();
        }

        /// <summary>Asks about the code that a file brings and about what it starts (a null text: nothing to ask); Enter does not accept.</summary>
        internal static bool Accepted(string code, string does)
            => (code == null || CautiousQuestion.Ask("Open model file", code, "Open and take its code"))
               && (does == null || CautiousQuestion.Ask("Open model file", does, "Open and accept it"));

        // code is compiled apart before it is asked about, which may take some seconds
        private static ModelFile.Incoming ReadFile(string file)
        {
            EditorUtility.DisplayProgressBar("Open model file", "Checking " + Path.GetFileName(file), 0.5f);
            try { return ModelFile.Read(file); } finally { EditorUtility.ClearProgressBar(); }
        }

        /// <summary>Says again what was said before the scripts were compiled.</summary>
        private void TellAgain()
        {
            string text = SessionState.GetString(ToldLaterKey, "");
            if (text.Length == 0) return;
            SessionState.EraseString(ToldLaterKey);
            told.Say(text, MessageType.Info);
        }

        private static string By(ModelFile.Incoming i) => i.Author.Length > 0 ? $" (by {i.Author})" : "";

        internal static string NewerText(ModelFile.Incoming i)
            => !i.IsNewer ? null : $"'{i.Title}' was made with SimuLean {i.MadeWith}, and yours is {RunnerRelease.Version}. It may use something that yours does not have, " +
                                   "and give other results.\n\nIt is safer to update SimuLean first.";

        internal static string CodeText(ModelFile.Incoming i)
        {
            var parts = new List<string>();
            if (i.Code.Count > 0)
                parts.Add($"'{i.Title}'{By(i)} brings C# or Python code that another person wrote:\n{Lines(i.Code)}\n\n" +
                          "Code can do anything on your computer that you can do. Open it only if you trust who sent it.");
            if (i.OtherCode.Count > 0)
                parts.Add($"Your project has other code of the same name:\n{Lines(i.OtherCode)}\n\nYours stays, and the model uses it: its results may be other than the sender's.");
            return parts.Count == 0 ? null : string.Join("\n\n", parts);
        }

        /// <summary>What it would do by itself on this computer, without code of its own; null when nothing.</summary>
        internal static string DoesText(ModelFile.Incoming i)
            => i.Does.Count == 0 ? null : $"'{i.Title}'{By(i)} does more than a simulation when you open it or press Play:\n{Lines(i.Does)}\n\n" +
                                          "Open it only if you know why, and trust who sent it.";

        internal static string ArrivedText(ModelFile.Incoming i, SimuLeanModels.Model m)
        {
            string text = $"'{m.DisplayName}'{By(i)} is now in My models, as a copy of your own: what you change here does not change the file, nor the model of who sent it. " +
                          "To send it back, export it.";
            text += NameText(i, m.Name);
            if (i.Code.Count > 0 && !i.CodeCompiles) text += $" If Unity shows errors in the Console, delete the code that came with it: {string.Join(", ", i.Code)}.";
            if (i.TakenOut.Count > 0) text += " Taken out of it: " + string.Join("; ", i.TakenOut) + ".";
            if (i.OldNames.Count > 0) text += " " + string.Join(" ", i.OldNames);
            var missing = i.MissingPacks;
            if (missing.Count > 0) text += $" Not installed: {PackInstaller.NameWithSize(missing)}, so some objects are not drawn.";
            return text;
        }

        /// <summary>Why a model that came has another name than it had; empty when it has the same.</summary>
        internal static string NameText(ModelFile.Incoming i, string name)
            => (i.OpensAs != i.Name ? $" It has the name of the file; its sender's model is called '{i.Name}'." : "")
               + (name != i.OpensAs ? $" You already had a model '{i.OpensAs}', which is as it was: this one is '{name}'." : "");

        // ── for the pictures ─────────────────────────────────────────────────

        internal void Tell(string text, string file = null) => told.Say(text, MessageType.Info, file);
    }
}
