using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SimuLean.Planning;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The programs that plan for the teams of this computer's user (<see cref="PlannerRegistry"/>): registered, tried, changed
    /// and forgotten here. No command does it: a person decides what runs with their permissions.
    /// </summary>
    public partial class SimuLeanWindow
    {
        private List<PlannerProgram> planners;
        private string plannersProblem;
        private DateTime plannersRead;                 // the file's time: another editor or a person may write it
        private PlannerForm plannerForm;               // the one being written (null: the form is closed)
        private string plannerFormProblem;
        private readonly Dictionary<string, Task<PlannerRegistry.Trial>> plannerTrials = new Dictionary<string, Task<PlannerRegistry.Trial>>();
        private readonly HashSet<Task> plannerTold = new HashSet<Task>();   // the ones over: read once per drawing, which counts its controls twice

        private void ReadPlanners()
        {
            DateTime written;
            try { written = File.GetLastWriteTimeUtc(PlannerRegistry.DefaultFile); }
            catch (Exception) { written = default; }   // no profile: Load says it below
            if (planners != null && written == plannersRead) return;
            plannersRead = written;
            plannersProblem = null;
            try { planners = PlannerRegistry.Load(); }
            catch (Exception e) { planners = new List<PlannerProgram>(); plannersProblem = e.Message; }
        }

        private void DrawPlanners()
        {
            if (Event.current.type == EventType.Layout || planners == null)
            {
                ReadPlanners();
                plannerTold.Clear();
                plannerTold.UnionWith(plannerTrials.Values.Where(t => t.IsCompleted));
            }
            GroupHeader("Planners", "Resources", "this computer, your user");
            EditorGUILayout.LabelField("Programs of yours (Python, a solver…) that decide the tasks of a team in batches: choose one in the team's " +
                                       "Planner. A model only names it, so each computer registers its own.", EditorStyles.wordWrappedMiniLabel);
            if (plannersProblem != null) EditorGUILayout.HelpBox(plannersProblem, MessageType.Error);
            foreach (var p in planners.ToList()) DrawPlannerRow(p);
            EditorGUILayout.LabelField("In C#, for every computer with this project: " + string.Join(", ", FleetPlanners.Names()), EditorStyles.wordWrappedMiniLabel);

            // a file that cannot be read is the user's to mend: writing it anew would lose what it holds
            using (new EditorGUI.DisabledScope(plannersProblem != null))
            {
                if (plannerForm != null) DrawPlannerForm();
                else
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button(new GUIContent("Register a Planner…", "A program that is already on this computer."), GUILayout.MinWidth(60)))
                            OpenPlannerForm(new PlannerForm(new PlannerProgram(), ""));
                        bool example = GUILayout.Button(new GUIContent("Create an Example in Python…", "Writes a small planner that works, to change it: it only needs Python."), GUILayout.MinWidth(60));
                        GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Create an Example in Python…");
                        if (example) NewPythonPlanner();
                    }
            }
        }

        private void DrawPlannerRow(PlannerProgram p)
        {
            plannerTrials.TryGetValue(p.Name, out var trial);
            bool trying = trial != null && !plannerTold.Contains(trial);
            var r = EditorGUILayout.GetControlRect();
            string what = string.Join(" ", new[] { p.Executable }.Concat(p.Arguments).Select(a => FileOf(a)));
            GUI.Label(new Rect(r.x + 10, r.y, r.width - 180, r.height),
                      new GUIContent($"{p.Name}   ({what})", string.Join("\n", new[] { p.Executable }.Concat(p.Arguments)) + (string.IsNullOrEmpty(p.Folder) ? "" : "\nin " + p.Folder)));
            using (new EditorGUI.DisabledScope(trying))
            {
                if (GUI.Button(new Rect(r.xMax - 166, r.y, 54, r.height), new GUIContent(trying ? "…" : "Test", "Starts it, asks it to plan a small example and checks its answer."), EditorStyles.miniButton))
                    TryPlanner(p);
                if (GUI.Button(new Rect(r.xMax - 110, r.y, 54, r.height), "Edit", EditorStyles.miniButton)) OpenPlannerForm(new PlannerForm(p, p.Name));
                if (GUI.Button(new Rect(r.xMax - 54, r.y, 54, r.height), new GUIContent("Forget", "Out of this list; its files are not touched."), EditorStyles.miniButton)
                    && EditorUtility.DisplayDialog("SimuLean", $"Forget the planner '{p.Name}'?\n\nThe models that name it will not run on this computer. Its files are not touched.", "Forget", "Cancel"))
                {
                    string problem = Registry(() => PlannerRegistry.Remove(p.Name));
                    if (problem == null) plannerTrials.Remove(p.Name);
                    else told.Say(problem, MessageType.Error);
                    GUIUtility.ExitGUI();
                }
            }
            if (trial == null || trying) return;
            var (text, good) = Told(trial.IsFaulted ? null : trial.Result, trial.Exception?.GetBaseException().Message);
            EditorGUILayout.HelpBox(text, good ? MessageType.Info : MessageType.Error);
        }

        private static string FileOf(string argument)
        {
            try { return Path.GetFileName(argument) is string f && f.Length > 0 ? f : argument; }
            catch (ArgumentException) { return argument; }
        }

        /// <summary>What a trial says to the user, and whether the planner may be used.</summary>
        internal static (string text, bool good) Told(PlannerRegistry.Trial trial, string failure = null)
        {
            if (trial == null) return (failure ?? "It could not be tried.", false);
            if (trial.Problem != null) return (trial.Problem, false);
            string parameters = trial.Hello == null || trial.Hello.Parameters.Count == 0 ? "none"
                : string.Join(", ", trial.Hello.Parameters.Select(p => FormattableString.Invariant($"{p.Key} = {p.Value}")));
            // a decimal point, as the parameters are written in the team
            return (FormattableString.Invariant($"It works: its plan for a small example is valid. It took {trial.StartSeconds:0.0} s to start and {trial.AnswerSeconds:0.00} s to plan. ") +
                    $"Its parameters: {parameters}.", true);
        }

        // Off the main thread: a program may take a minute to start.
        private void TryPlanner(PlannerProgram p)
        {
            var trial = Task.Run(() =>
            {
                try { return PlannerRegistry.Try(p); }
                finally { ExternalPlanner.CloseUnused(); }   // it would keep the script's folder in use
            });
            plannerTrials[p.Name] = trial;
            trial.ContinueWith(_ => needsRepaint = true);
        }

        private void OpenPlannerForm(PlannerForm form)
        {
            plannerForm = form;
            plannerFormProblem = null;
            GUI.FocusControl(null);
        }

        private void DrawPlannerForm()
        {
            var p = plannerForm.Program;
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(plannerForm.Was.Length == 0 ? "A new planner" : $"Planner {plannerForm.Was}", EditorStyles.boldLabel);
            p.Name = EditorGUILayout.TextField(new GUIContent("Name", "What the models call it."), p.Name);
            using (new EditorGUILayout.HorizontalScope())
            {
                p.Executable = EditorGUILayout.TextField(new GUIContent("Program", "The full path of what is started: for a planner in Python, python.exe."), p.Executable);
                if (GUILayout.Button("…", GUILayout.Width(24))) p.Executable = Picked("The program (for Python, python.exe)", Application.platform == RuntimePlatform.WindowsEditor ? "exe" : "", p.Executable);
            }
            using (new EditorGUI.DisabledScope(plannerForm.ArgumentsKept))
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(new GUIContent("Arguments", "One per line: for a planner in Python, first the full path of the script. No quotes."));
                plannerForm.Arguments = EditorGUILayout.TextArea(plannerForm.Arguments, GUILayout.MinHeight(34), GUILayout.MinWidth(60));   // a long path must not widen the tab
                if (GUILayout.Button(new GUIContent("…", "Adds a file."), GUILayout.Width(24)))
                {
                    string file = Picked("A file to give it (the script)", "", null);
                    if (!string.IsNullOrEmpty(file)) plannerForm.Arguments = (plannerForm.Arguments.TrimEnd() + "\n" + file).TrimStart();
                }
            }
            if (plannerForm.ArgumentsKept)
                EditorGUILayout.HelpBox("One of its arguments is empty, has several lines or begins or ends with a space: they are kept as they are. Change them in planners.json.", MessageType.Info);
            p.Folder = EditorGUILayout.TextField(new GUIContent("Folder", "Where it runs. Empty: the folder of its script."), p.Folder);
            p.MaxProcesses = EditorGUILayout.IntField(new GUIContent("Processes at once", "One per run at the same time. A solver with a licence for one: 1."), p.MaxProcesses);
            p.AnswerSeconds = EditorGUILayout.DoubleField(new GUIContent("Seconds to answer", "Real time for one plan. Past it the run stops with an error."), p.AnswerSeconds);
            p.StartSeconds = EditorGUILayout.DoubleField(new GUIContent("Seconds to start", "Real time to start and greet."), p.StartSeconds);
            EditorGUILayout.HelpBox("It will run with your permissions, as any program you open: read a planner written by somebody else before registering it.", MessageType.Warning);
            if (plannerFormProblem != null) EditorGUILayout.HelpBox(plannerFormProblem, MessageType.Error);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Register and Test")) SavePlannerForm();
                if (GUILayout.Button("Cancel", GUILayout.Width(80))) { plannerForm = null; GUIUtility.ExitGUI(); }
            }
            EditorGUILayout.EndVertical();
        }

        private static string Picked(string title, string extension, string now)
        {
            string folder = "";
            try { if (!string.IsNullOrEmpty(now)) folder = Path.GetDirectoryName(now); } catch (ArgumentException) { }
            string file = EditorUtility.OpenFilePanel(title, folder, extension);
            GUI.FocusControl(null);   // a field being written would keep its old text
            return string.IsNullOrEmpty(file) ? now : file.Replace('/', Path.DirectorySeparatorChar);
        }

        private void SavePlannerForm()
        {
            var form = plannerForm;
            var p = form.Written();
            if (p.Name != form.Was && planners.Any(o => o.Name == p.Name)
                && !EditorUtility.DisplayDialog("SimuLean", $"There is already a planner '{p.Name}' on this computer. Replace it?", "Replace", "Cancel")) return;
            plannerFormProblem = Registry(form.Save);
            if (plannerFormProblem != null) return;
            plannerTrials.Remove(form.Was);
            plannerForm = null;
            TryPlanner(p);
            GUIUtility.ExitGUI();
        }

        // Does it and reads the list again; what went wrong, or null.
        private string Registry(Action change)
        {
            try { change(); return null; }
            catch (Exception e) when (e is ArgumentException || e is FormatException || e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException)
            {
                return e.Message;
            }
            finally { planners = null; }
        }

        private void NewPythonPlanner()
        {
            string file = EditorUtility.SaveFilePanel("A new planner in Python", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "my_planner", "py");
            if (string.IsNullOrEmpty(file)) return;
            try { PlannerExample.Create(file); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { told.Say(e.Message, MessageType.Error); return; }
            string python = planners.Select(o => o.Executable).FirstOrDefault(x => FileOf(x ?? "").StartsWith("python", StringComparison.OrdinalIgnoreCase));
            OpenPlannerForm(new PlannerForm(new PlannerProgram
            {
                Name = Path.GetFileNameWithoutExtension(file), Executable = python, Arguments = { file.Replace('/', Path.DirectorySeparatorChar) },
            }, ""));
            GUIUtility.ExitGUI();
        }
    }

    /// <summary>A registered program while a person writes it: the arguments as a text, one per line.</summary>
    internal sealed class PlannerForm
    {
        internal readonly PlannerProgram Program;
        /// <summary>The name it had ("" = a new one).</summary>
        internal readonly string Was;
        internal string Arguments;
        /// <summary>Its arguments cannot be told one per line: the form leaves them as they are.</summary>
        internal readonly bool ArgumentsKept;

        internal PlannerForm(PlannerProgram p, string was)
        {
            Program = new PlannerProgram
            {
                Name = p.Name, Executable = p.Executable, Folder = p.Folder, Arguments = p.Arguments.ToList(),
                MaxProcesses = p.MaxProcesses, StartSeconds = p.StartSeconds, AnswerSeconds = p.AnswerSeconds,
            };
            Was = was;
            Arguments = string.Join("\n", p.Arguments);
            ArgumentsKept = !Lines(Arguments).SequenceEqual(p.Arguments);
        }

        private static List<string> Lines(string text) => (text ?? "").Split('\n').Select(a => a.Trim()).Where(a => a.Length > 0).ToList();

        /// <summary>The program as it is written now.</summary>
        internal PlannerProgram Written()
        {
            Program.Name = (Program.Name ?? "").Trim();
            Program.Executable = (Program.Executable ?? "").Trim();
            Program.Folder = string.IsNullOrWhiteSpace(Program.Folder) ? null : Program.Folder.Trim();
            if (!ArgumentsKept) Program.Arguments = Lines(Arguments);
            return Program;
        }

        /// <summary>Registers it, in place of the one it was.</summary>
        internal void Save()
        {
            PlannerRegistry.Add(Written());
            if (Was.Length > 0 && Was != Program.Name) PlannerRegistry.Remove(Was);
        }
    }

    /// <summary>A planner in Python to start from: the script and the package it needs, together in a folder of the user's.</summary>
    internal static class PlannerExample
    {
        internal const string Package = "simulean_planner.py";

        /// <summary>Writes it as <paramref name="file"/>, with the package beside it unless there is one already.</summary>
        internal static void Create(string file)
        {
            string source = Path.Combine(ResultsOutput.ProjectRoot, "Tools", "Planner");
            string template = Path.Combine(source, "my_planner.py"), package = Path.Combine(source, Package);
            if (!File.Exists(template) || !File.Exists(package))
                throw new IOException($"The example is not in this project: its folder {Path.Combine("Tools", "Planner")} is missing.");
            string beside = Path.Combine(Path.GetDirectoryName(file), Package);
            if (string.Equals(Path.GetFileName(file), Package, StringComparison.OrdinalIgnoreCase))
                throw new IOException($"'{Package}' is the name of the package the planner needs: give it another.");
            if (Path.GetFullPath(file) != Path.GetFullPath(template)) File.Copy(template, file, true);
            if (!File.Exists(beside)) File.Copy(package, beside);
        }
    }
}
