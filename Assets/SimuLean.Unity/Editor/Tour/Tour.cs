using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>A tutorial as data: what is learnt, the model it starts from and its steps. <see cref="GuidedTour"/> follows it or makes its finished model, and
    /// the window and the menu show it from <see cref="GuidedTour.All"/>.</summary>
    internal sealed class Tour
    {
        /// <summary>One step: what is asked, what shows that it is done and what does it for the person.</summary>
        internal sealed class Step
        {
            public string Name, Text;
            /// <summary>What it is made of, each with whether it is done; the step is done when all are.</summary>
            public Func<(string what, bool done)[]> Parts;
            public Action Enter, Help;
            /// <summary>What has a frame round it now: only what is still to be done.</summary>
            public Func<IEnumerable<string>> Marks;
            /// <summary>The objects that it asks to click or to drag from the Hierarchy: their rows have a frame until they are selected.</summary>
            public Func<IEnumerable<Component>> Pick;
            /// <summary>It asks to look at something, and nothing that is done proves that it has been seen: with its parts done, it ends with <i>Next</i>.</summary>
            public bool Look;
            /// <summary>What there was to find, said once the person goes on; null when there is no telling, or when the next step says it.</summary>
            public Func<string> Answer;
            /// <summary>What it draws in the Scene view while it is the present one, as the places where things go.</summary>
            public Action Draw;
            /// <summary>It is done in an open layout: with the base open again, as at the end, it cannot be seen in the scene.</summary>
            public bool InLayout;
            /// <summary>What it needs beyond the model.</summary>
            public Needs Needs;
            public bool Done => Parts().All(p => p.done);
        }

        /// <summary>What a step needs beyond the model: the person's windows, the scene saved, Play, or a run or an experiment that ends. Those of
        /// <see cref="Nothing"/> make the model: their help, one after the other, gives the finished one.</summary>
        internal enum Needs { Nothing, Windows, Saving, Play, Run, Experiment }

        internal enum Difficulty { Basic, Intermediate, Advanced }

        /// <summary>The start of the names of the preferences that keep the progress (the tests have their own).</summary>
        internal static string Prefs = "SimuLean.Tour.";

        /// <summary>Names its progress: it does not change when the title does.</summary>
        public string Id;
        public string Title;
        /// <summary>What is learnt, in a line.</summary>
        public string Learn;
        public Difficulty Level;
        public int Minutes;
        /// <summary>The content pack whose models it uses; null when the core is enough.</summary>
        public string Pack;
        /// <summary>What the finished model is and what to do with it, for whoever opens it without having made it.</summary>
        public string About;
        /// <summary>The name of the model it makes, and what lays in it, before the first step, all that the lesson is not about (null: it starts empty).</summary>
        public string Model;
        public Action Lay;
        public Step[] Steps;
        /// <summary>Takes from the windows what following it leaves there, beyond what every tutorial does.</summary>
        public Action Clean;
        /// <summary>The last card: what has been seen, and where to go on.</summary>
        public string EndTitle, EndText, EndOffer;

        /// <summary>The step it is at; past the last one, the end.</summary>
        public int At { get => EditorPrefs.GetInt(Prefs + Id + ".Step", 0); set => EditorPrefs.SetInt(Prefs + Id + ".Step", value); }
        /// <summary>The scene of the model being made, wherever it is now; empty when there is none any more.</summary>
        public string ScenePath { get => SceneAt(".Scene"); set => KeepScene(".Scene", value); }
        /// <summary>It has been followed to its end once; starting again does not take that back.</summary>
        public bool Finished { get => EditorPrefs.GetBool(Prefs + Id + ".Finished", false); set => EditorPrefs.SetBool(Prefs + Id + ".Finished", value); }
        /// <summary>The scene of the finished model that the person looked at last, not the one they make; empty when there is none.</summary>
        public string FinishedModel { get => SceneAt(".Seen"); set => KeepScene(".Seen", value); }
        /// <summary>When its model was made: what an older model of the same name ran is not of this one.</summary>
        public DateTime Begun
        {
            get => new DateTime(long.TryParse(EditorPrefs.GetString(Prefs + Id + ".Begun", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out long ticks) ? ticks : 0);
            set => EditorPrefs.SetString(Prefs + Id + ".Begun", value.Ticks.ToString(CultureInfo.InvariantCulture));
        }
        /// <summary>What was found in a step, to be read again; null when nothing was said of it.</summary>
        public string Found(int step) => EditorPrefs.GetString(Prefs + Id + ".Found." + step, "") is string found && found.Length > 0 ? found : null;
        public void Keep(int step, string found) => EditorPrefs.SetString(Prefs + Id + ".Found." + step, found ?? "");

        /// <summary>A new model is made from its first step: nothing found with the one before is left. Whether it has ever been done stays.</summary>
        public void Restart(string scene)
        {
            ScenePath = scene;
            At = 0;
            Begun = DateTime.Now;
            for (int i = 0; i < Steps.Length; i++) EditorPrefs.DeleteKey(Prefs + Id + ".Found." + i);
        }

        public bool EverStarted => EditorPrefs.GetString(Prefs + Id + ".Scene", "").Length > 0;
        /// <summary>There is a model to go on with, be it at its first step.</summary>
        public bool Unfinished => At < Steps.Length && ScenePath.Length > 0;

        // A scene is kept by its id, which it takes with it when it is renamed or moved.
        private string SceneAt(string key)
        {
            string path = AssetDatabase.GUIDToAssetPath(EditorPrefs.GetString(Prefs + Id + key, ""));
            return AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null ? path : "";
        }

        private void KeepScene(string key, string path) => EditorPrefs.SetString(Prefs + Id + key, AssetDatabase.AssetPathToGUID(path));

        /// <summary>Where the person is with it, for the lists.</summary>
        public string Progress => Unfinished ? $"step {At + 1} of {Steps.Length}" : Finished ? "done" : $"{Minutes} min";

        public bool LacksPack => Pack != null && !LibraryModels.IsInstalled(Pack);

        internal void Forget()
        {
            foreach (string key in new[] { ".Step", ".Scene", ".Finished", ".Seen", ".Begun" }) EditorPrefs.DeleteKey(Prefs + Id + key);
            for (int i = 0; i < Steps.Length; i++) EditorPrefs.DeleteKey(Prefs + Id + ".Found." + i);
        }
    }
}
