using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimuLean.Results;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// How the editor tells what came of something, the same everywhere:
    /// <list type="bullet">
    /// <item>nothing to do about it → a <see cref="Notice"/>, a line at the edge of the window it was done in, which goes by itself;</item>
    /// <item>something to read, or that went wrong → a <see cref="ToldStrip"/> under the button that was pressed, which stays;</item>
    /// <item>what a model lacks → Model Check;</item>
    /// <item>a dialog asks before something is lost, or refuses what was asked for where no panel of its own is in sight.</item>
    /// </list>
    /// The console is a log: never the only place an answer is in.
    /// </summary>
    internal static class Notice
    {
        private const string Name = "simulean-notice";

        /// <summary>Says <paramref name="text"/> at the edge of a window for as long as it takes to read.</summary>
        public static void Show(EditorWindow over, string text)
        {
            if (over == null || string.IsNullOrEmpty(text)) return;
            var root = over.rootVisualElement;
            root.Q(Name)?.RemoveFromHierarchy();
            var place = new VisualElement { name = Name, pickingMode = PickingMode.Ignore };
            place.style.position = Position.Absolute;
            place.style.left = place.style.right = 0;
            // in the Scene view under the line of the tools, elsewhere at the foot, where it hides nothing
            if (over is SceneView) place.style.top = 40; else place.style.bottom = 12;
            place.style.alignItems = Align.Center;
            var line = new Label(text) { pickingMode = PickingMode.Ignore };
            line.style.maxWidth = Length.Percent(80);
            line.style.whiteSpace = WhiteSpace.Normal;
            line.style.paddingLeft = line.style.paddingRight = 12;
            line.style.paddingTop = line.style.paddingBottom = 5;
            line.style.color = Color.white;
            line.style.backgroundColor = new Color(0.1f, 0.1f, 0.1f, 0.88f);
            line.style.borderTopLeftRadius = line.style.borderTopRightRadius = line.style.borderBottomLeftRadius = line.style.borderBottomRightRadius = 6;
            place.Add(line);
            root.Add(place);
            place.schedule.Execute(place.RemoveFromHierarchy).StartingIn((long)(1000 * Mathf.Clamp(1.2f + text.Length * 0.05f, 2f, 9f)));
            over.Repaint();
        }

        /// <summary>In the Scene view: what the scene tools and the menus did.</summary>
        public static void InScene(string text) => Show(SceneView.lastActiveSceneView, text);

        /// <summary>In the window in use, else in the Scene view.</summary>
        public static void Here(string text) => Show(EditorWindow.focusedWindow != null ? EditorWindow.focusedWindow : SceneView.lastActiveSceneView, text);
    }

    /// <summary>The answer to a button, under it until the next one or until it is closed.</summary>
    internal sealed class ToldStrip
    {
        private string text, file;
        private MessageType kind;
        private bool laidOut;

        /// <param name="file">A file it is about, which a button shows in its folder.</param>
        public void Say(string text, MessageType kind, string file = null) { this.text = text; this.kind = kind; this.file = file; }
        public void Clear() => text = null;
        /// <summary>What it says now.</summary>
        internal (string text, MessageType kind) Said => (text, kind);

        public void Draw()
        {
            // what a button has just said is drawn from the next layout on: Unity gives up a panel whose controls change between the two
            if (Event.current.type == EventType.Layout) laidOut = !string.IsNullOrEmpty(text);
            if (!laidOut) return;
            EditorGUILayout.HelpBox(text ?? "", kind);
            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (file != null && GUILayout.Button(new GUIContent("Show in folder", file), EditorStyles.miniButton)) EditorUtility.RevealInFinder(file);
            bool close = GUILayout.Button("Close", EditorStyles.miniButton);
            EditorGUILayout.EndHorizontal();
            if (close) Clear();
        }

        /// <summary>Does <paramref name="work"/>; what goes wrong is said, after <paramref name="failed"/>.</summary>
        public void Try(Action work, string failed)
        {
            Clear();
            try { work(); }
            catch (Exception e) when (!(e is ExitGUIException)) { Say(failed + ": " + e.Message, MessageType.Error); }
        }

        /// <summary>Does <paramref name="work"/> and says here what it writes to the console, or <paramref name="silent"/> when that is nothing.</summary>
        public void Listen(Action work, string silent)
        {
            var lines = new List<string>();
            var worst = MessageType.Info;
            void Hear(string line, string stack, LogType type)
            {
                lines.Add(line);
                var now = type == LogType.Log ? MessageType.Info : type == LogType.Warning ? MessageType.Warning : MessageType.Error;
                if (now > worst) worst = now;
            }
            Application.logMessageReceived += Hear;
            try { Try(work, "It could not be done"); }
            finally { Application.logMessageReceived -= Hear; }
            if (string.IsNullOrEmpty(text)) Say(lines.Count == 0 ? silent : string.Join("\n", lines.Take(12)) + (lines.Count > 12 ? $"\n… {lines.Count - 12} more in the Console" : ""), worst);
        }

        /// <summary>Writes results to the results folder, and says which files.</summary>
        public void Export(ResultSet set, ResultFormats formats) => Try(() =>
        {
            var written = ResultsOutput.Export(set, formats, ResultsOutput.ProjectRoot);
            if (written.Count > 0) Say("Written: " + string.Join(", ", written.Select(Path.GetFileName)), MessageType.Info, written[0]);
        }, "The results could not be exported");

        /// <summary>The button that asks in which format the data of some results are written.</summary>
        /// <param name="set">Null: only <paramref name="others"/> can be chosen.</param>
        /// <param name="others">More entries, after a line.</param>
        /// <param name="first">Entries before the formats, with a line after them.</param>
        public void ExportButton(ResultSet set, GUIStyle style, Action<GenericMenu> others = null, Action<GenericMenu> first = null)
        {
            var label = new GUIContent("Export ▾", "Writes these results in the format you choose, to the results folder.");
            var place = GUILayoutUtility.GetRect(label, style);
            if (GUI.Button(place, label, style)) ExportMenu(set, others, first).DropDown(place);
        }

        internal GenericMenu ExportMenu(ResultSet set, Action<GenericMenu> others, Action<GenericMenu> first = null)
        {
            var menu = new GenericMenu();
            if (first != null) { first(menu); menu.AddSeparator(""); }
            void Entry(string text, ResultFormats formats)
            {
                if (set == null) menu.AddDisabledItem(new GUIContent(text));
                else menu.AddItem(new GUIContent(text), false, () => { Export(set, formats); UnityEditorInternal.InternalEditorUtility.RepaintAllViews(); });
            }
            Entry("Excel workbook (.xlsx)", ResultFormats.Excel);
            Entry("CSV, a file for each table", ResultFormats.Csv);
            Entry("JSON, which this window opens again", ResultFormats.Json);
            Entry("Project database (SQLite)", ResultFormats.Sqlite);
            var usual = SimuLeanProjectSettings.Load().defaultFormats;
            if ((usual & (usual - 1)) != 0) { menu.AddSeparator(""); Entry("Those of the Settings tab: " + usual, usual); }
            if (others != null) { menu.AddSeparator(""); others(menu); }
            return menu;
        }
    }
}
