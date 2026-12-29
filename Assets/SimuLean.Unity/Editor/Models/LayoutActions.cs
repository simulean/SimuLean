using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// What a person does with the layouts of the open scene, from the SimuLean window and the scene view's Layout bar: new,
    /// open, save, back to the base, differences, rename and delete. Work that would be lost is asked about first.
    /// </summary>
    [InitializeOnLoad]
    internal static class LayoutActions
    {
        internal sealed class Row { public string Name, Note, Problem; public int Edits; }

        /// <summary>The list, the open layout or the last differences changed: who draws them draws again.</summary>
        internal static event Action Changed;

        /// <summary>Asks: title, text, yes, cancel, no; 0 = yes, 1 = cancel, 2 = no (the editor's dialog; a test answers instead).</summary>
        internal static Func<string, string, string, string, string, int> Ask = (title, text, yes, cancel, no) =>
        {
            EditorUtility.ClearProgressBar();   // it would lie over the question
            if (string.IsNullOrEmpty(no)) return EditorUtility.DisplayDialog(title, text, yes, cancel) ? 0 : 1;
            return EditorUtility.DisplayDialogComplex(title, text, yes, cancel, no);
        };

        /// <summary>The last differences asked for: of which layout, a line each.</summary>
        internal static (string name, List<string> lines) Told => toldFor == SceneManager.GetActiveScene().path ? told : default;

        private static (string name, List<string> lines) told;
        private static string listedFor, toldFor;
        private static List<Row> rows;

        static LayoutActions()
        {
            EditorApplication.projectChanged += Refresh;
            EditorSceneManager.activeSceneChangedInEditMode += (_, _) => Refresh();
        }

        private static void Refresh() { rows = null; Changed?.Invoke(); }

        /// <summary>The layouts of the open scene (empty when it is untitled).</summary>
        internal static List<Row> Rows
        {
            get
            {
                string path = SceneManager.GetActiveScene().path;
                if (rows != null && listedFor == path) return rows;
                listedFor = path;
                rows = new List<Row>();
                if (string.IsNullOrEmpty(path)) return rows;
                foreach (string name in LayoutFiles.Names(path))
                    try
                    {
                        var l = LayoutFiles.Read(path, name);
                        rows.Add(new Row { Name = name, Note = l.Note, Edits = l.Operations.Count + SceneEdits.Count(l.ByHand) });
                    }
                    catch (ArgumentException e) { rows.Add(new Row { Name = name, Problem = e.Message }); }
                return rows;
            }
        }

        internal static string OpenName => LayoutReplay.Open?.name;
        /// <summary>The scene has changes that neither the open layout nor the scene's file has.</summary>
        internal static bool Unsaved => SceneManager.GetActiveScene().isDirty;

        /// <summary>Does <paramref name="work"/> after the current GUI pass (a scene is not opened in the middle of one), with a
        /// progress bar; what goes wrong is told in a dialog.</summary>
        internal static void Later(string doing, Action work)
            => EditorApplication.delayCall += () =>
            {
                try
                {
                    EditorUtility.DisplayProgressBar("SimuLean", doing, 0.5f);
                    work();
                }
                catch (Exception e) when (e is ArgumentException || e is InvalidOperationException)
                {
                    EditorUtility.ClearProgressBar();
                    EditorUtility.DisplayDialog("Layouts", e.Message, "OK");
                }
                finally { EditorUtility.ClearProgressBar(); Refresh(); }
            };

        /// <summary>Goes back to the base, asking first about work the open layout has not. False: the person stays.</summary>
        internal static bool Leave()
        {
            // also when the active scene is another of the open ones
            if (LayoutReplay.ProtectedScene is var shown && shown.Length > 0 && SceneManager.GetSceneByPath(shown).isLoaded) Alone();
            if (!(OpenName is string name)) return true;
            Idle();
            if (Unsaved)
            {
                int pick = Ask("Layouts", $"The layout '{name}' has changes that are not saved.", "Save layout", "Cancel", "Don't save");
                if (pick == 1) return false;
                if (pick == 0) Warn(LayoutReplay.SaveOpen(name).done.Warnings);
            }
            EditorSceneManager.OpenScene(SceneManager.GetActiveScene().path, OpenSceneMode.Single);
            Refresh();
            return true;
        }

        // opening the scene again would cancel what its Experimenter or Optimizer runs
        private static void Idle()
        {
            if (LayoutReplay.AtWork() is string busy) throw new InvalidOperationException(busy);
        }

        // the base is opened alone: another scene open beside it would close with its changes
        private static void Alone()
        {
            if (SceneManager.sceneCount > 1) throw new InvalidOperationException("Other scenes are open beside this one: close them first (nothing was changed).");
        }

        // the base with nothing to lose: a layout is made from the scene as saved
        internal static bool AtTheBase()
        {
            Idle();
            if (!Leave()) return false;
            var scene = SceneManager.GetActiveScene();
            if (!scene.isDirty) return true;
            if (Ask("Layouts", "The scene has changes that are not saved. A layout is made from the scene as saved.\n\nTo keep the changes as a layout instead, cancel and use New.",
                    "Save the scene", "Cancel", "") != 0) return false;
            return EditorSceneManager.SaveScene(scene);
        }

        internal static void Open(string name)
        {
            if (string.Equals(name, OpenName, StringComparison.OrdinalIgnoreCase) || !AtTheBase()) return;
            Warn(LayoutReplay.OpenOn(LayoutFiles.Read(SceneManager.GetActiveScene().path, name)).Warnings);
        }

        /// <summary>A new layout from what the scene shows: the base, the changes made on it, or the open layout.</summary>
        internal static void New(string name) => Warn(LayoutReplay.SaveOpen(name).done.Warnings);

        internal static void Save()
        {
            if (!(OpenName is string name)) return;
            Warn(LayoutReplay.SaveOpen(name).done.Warnings);
            if (told.name == name) Forget();   // they were of the layout as it was
        }

        internal static void Rename(string name, string newName)
        {
            if (string.Equals(name, OpenName, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException($"'{name}' is open: go back to the base to rename it.");
            LayoutFiles.Rename(SceneManager.GetActiveScene().path, name, newName);
        }

        internal static void Delete(string name)
        {
            if (Ask("Delete layout", $"Move the layout '{name}' to the trash? The base and the other layouts stay as they are.", "Move to trash", "Cancel", "") != 0) return;
            string path = SceneManager.GetActiveScene().path;
            if (name == OpenName) { Alone(); Idle(); }
            if (name == OpenName) EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            LayoutFiles.Delete(path, name);
        }

        /// <summary>What <paramref name="name"/> changes from the base, a line each (<see cref="Told"/>); the scene shows afterwards
        /// what it showed.</summary>
        internal static void Differences(string name)
        {
            string open = OpenName;
            if (!AtTheBase()) return;
            var said = JObject.FromObject(SimuLeanCommands.Layout("diff", name));
            var lines = (said["moved"] as JArray ?? new JArray()).Select(x => (string)x).ToList();
            var model = (said["modelChanges"] as JArray ?? new JArray()).Select(x => (string)x).ToList();
            lines.Add(model.Count == 0 ? "The simulated model is the same as the base's." : "In the simulated model:");
            lines.AddRange(model.Select(x => "    " + x));
            var problems = (said["newProblems"] as JArray ?? new JArray()).Concat(said["warnings"] as JArray ?? new JArray()).Select(x => (string)x).ToList();
            if (problems.Count > 0) lines.Add("To look at:");
            lines.AddRange(problems.Select(x => "    " + x));
            if (open != null) LayoutReplay.OpenOn(LayoutFiles.Read(SceneManager.GetActiveScene().path, open));
            told = (name, lines);
            toldFor = SceneManager.GetActiveScene().path;
        }

        internal static void Forget() => told = default;

        private static (string scene, List<string> lines) warned;
        /// <summary>What the last layout made or opened leaves to look at.</summary>
        internal static List<string> Warnings => warned.lines != null && warned.scene == SceneManager.GetActiveScene().path ? warned.lines : null;
        internal static void ForgetWarnings() => warned = default;

        private static void Warn(List<string> warnings)
        {
            foreach (string w in warnings) Debug.LogWarning("[SimuLean] " + w);
            warned = warnings.Count > 0 ? (SceneManager.GetActiveScene().path, warnings) : default;
            if (warnings.Count > 0) Notice.InScene(warnings.Count == 1 ? warnings[0] : $"{warnings.Count} things to look at: SimuLean window, Model tab, under the layouts");
        }
    }
}
