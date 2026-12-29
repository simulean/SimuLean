using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using SimuLean.Optimization;
using SimuLean.Serialization;
using Unity.Pipeline.Commands;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Several layouts of the open scene's model (<see cref="LayoutFiles"/>): an agent gives a layout as a list of edits and
    /// the scene stays as it was saved.
    /// </summary>
    public static partial class SimuLeanCommands
    {
        /// <summary>At most this many lines of differences in an answer (the count of the rest is given; detail=full gives all).</summary>
        private const int MaxDifferences = 40;

        [CliCommand("simulean_layout", "Several layouts of the open scene's model, kept beside it (Layouts/<scene>/<name>.json) as the edits that make " +
                                       "them from the scene as saved, the base. action: list (default: each with whether it still fits the base, fits (null: only opening it tells), and why not; with name: that layout's edits), save (name + operations: " +
                                       "the edits are tried on the base, the walk grids and filled matrices follow, and the answer says what moved, what " +
                                       "changes in the simulated model and the problems the base does not have; the scene is left as it was saved — nothing to " +
                                       "undo; append=true adds the edits to the layout's; validateOnly=true writes nothing), open (the scene shows the layout, in place of the one shown when that has no unsaved change; its " +
                                       "file is not saved meanwhile. Change it with any command, then save without operations keeps it), base (back to the scene as saved), diff (name against the base, or against " +
                                       "another layout with compareTo), delete. It needs the scene saved.", Tags = new[] { Tag })]
        public static object Layout(
            [CliArg("action", "list | save | open | base | diff | delete.")] string action = "list",
            [CliArg("name", "The layout (save: a new one, or one to replace; letters, digits, spaces, _ and -, a letter or digit first, at most 64, not 'base').")] string name = "",
            [CliArg("operations", "save: the edits, a JSON array as simulean_apply takes, from the base (not from another layout). Empty with a layout open: what the scene shows.")] string operations = "",
            [CliArg("append", "save: add the operations after the ones the layout has.")] bool append = false,
            [CliArg("compareTo", "diff: the layout to compare with (empty or base = the base).")] string compareTo = "",
            [CliArg("value", "save: a note kept with the layout.")] string value = "",
            [CliArg("validateOnly", "save: try it and answer the same, without writing the layout.")] bool validateOnly = false,
            [CliArg("force", "base: go back even when the model was changed after the layout was opened (those changes are lost). save: replace a layout that keeps changes made by hand.")] bool force = false,
            [CliArg("detail", "full: every difference (default: the first ones and the count).")] string detail = "")
            => AgentReply.Of(() => LayoutOf((action ?? "").Trim().ToLowerInvariant(), (name ?? "").Trim(), operations, append, (compareTo ?? "").Trim(), value,
                                            validateOnly, force, detail));

        private static object LayoutOf(string action, string name, string operations, bool append, string compareTo, string note, bool validateOnly, bool force, string detail)
        {
            string d = (detail ?? "").Trim().ToLowerInvariant();
            if (d.Length > 0 && d != "full" && d != "summary") throw new ArgumentException($"detail: '{detail}' is not summary or full.");
            bool full = d == "full";
            if (action.Length == 0) action = "list";
            void Only(bool given, string what, string of) { if (given && action != of) throw new ArgumentException($"{what}: taken with action={of} only."); }
            Only(!string.IsNullOrWhiteSpace(operations), "operations", "save");
            Only(append, "append", "save");
            Only(validateOnly, "validateOnly", "save");
            Only(!string.IsNullOrWhiteSpace(note), "value", "save");
            Only(compareTo.Length > 0, "compareTo", "diff");
            if (force && action != "save") Only(true, "force", "base");
            string path = SceneManager.GetActiveScene().path;
            switch (action)
            {
                case "list": return name.Length > 0 ? LayoutRead(path, name) : LayoutList(path);
                case "save" when LayoutReplay.Open is var (shown, _) && string.IsNullOrWhiteSpace(operations):
                {
                    if (validateOnly || append) throw new ArgumentException("save: without operations it keeps what the open layout shows; append and validateOnly go with operations.");
                    RefuseExampleLayout(path);
                    LayoutLook from = null;
                    var (kept, done) = LayoutReplay.SaveOpen(name.Length > 0 ? name : shown, note, () => from = Look());
                    var answer = Saved(kept, done, from, Look(), path, full);
                    answer["byHand"] = SceneEdits.Count(kept.ByHand);
                    return AgentReply.With(answer, null, done.Warnings);
                }
                case "save": return LayoutSave(path, name, operations, append, note, validateOnly, force, full);
                case "open":
                {
                    var layout = LayoutFiles.Read(path, name);
                    string closed = CloseFor(layout.Name, path);
                    LayoutReplay.Replayed done;
                    try { done = LayoutReplay.OpenOn(layout); }
                    catch (Exception e) when (closed != null && (e is ArgumentException || e is InvalidOperationException)) { throw new ArgumentException($"{e.Message} The layout '{closed}', which was open, was closed for it: the scene shows the base.", e); }
                    done.Warnings.Add("The scene shows the layout, and its file is not saved meanwhile. Keep the changes you make now with action=save (no operations); action=base " +
                                      "goes back and loses them.");
                    return new { opened = layout.Name, closed, edits = layout.Operations.Count, byHand = SceneEdits.Count(layout.ByHand), baked = done.Baked, refilled = done.Refilled, warnings = done.Warnings };
                }
                case "base": return LayoutBack(path, force);
                case "diff": return LayoutDiff(path, name, compareTo, full);
                case "delete":
                {
                    string found = LayoutFiles.Read(path, name).Name;
                    RefuseExampleLayout(path);
                    if (LayoutReplay.Open is var (open, _) && open == found) throw new InvalidOperationException($"delete: '{found}' is open: go back to the base first (action=base).");
                    LayoutFiles.Delete(path, found);
                    return new { deleted = found, note = "Its file is in the system's trash.", layouts = LayoutFiles.Names(path) };
                }
                default: throw new ArgumentException($"action: '{action}' is not one of list, save, open, base, diff, delete.");
            }
        }

        // the open layout gives its place to another when nothing is lost with it; its name, or null when none was open
        private static string CloseFor(string next, string path)
        {
            if (!(LayoutReplay.Open is var (shown, state)) || UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) return null;
            if (SceneManager.sceneCount > 1) throw new InvalidOperationException("open: other scenes are open beside the model: nothing was changed.");
            if (LayoutReplay.AtWork() is string busy) throw new InvalidOperationException("open: " + busy);
            if (LayoutReplay.Unsaved(state))
                throw new InvalidOperationException($"open: '{shown}' is open with unsaved changes, and opening '{next}' would lose them: nothing was changed. Keep them as edits of the layout " +
                                                    "(action=save, without operations), or go back to the base without them (action=base force=true).");
            EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            return shown;
        }

        private static object LayoutList(string path)
        {
            var open = LayoutReplay.Open;
            // the fingerprint of the base, and whether a layout fits it: only the saved scene says so
            string now = open == null && !SceneManager.GetActiveScene().isDirty && LayoutFiles.Names(path).Count > 0 ? ModelComparison.Fingerprint(SceneStudy.ModelOf()) : null;
            var layouts = new List<object>();
            var problems = new List<string>();
            foreach (string n in LayoutFiles.Names(path))
                try
                {
                    var l = LayoutFiles.Read(path, n);
                    bool certain = false;
                    var conflicts = now == null ? null : LayoutReplay.Conflicts(l, out certain);
                    var row = new Dictionary<string, object>
                    {
                        ["name"] = l.Name, ["note"] = l.Note, ["edits"] = l.Operations.Count, ["byHand"] = SceneEdits.Count(l.ByHand),
                        ["baseChanged"] = now == null ? (bool?)null : l.Base != now, ["fits"] = certain ? conflicts.Count == 0 : (bool?)null,
                    };
                    if (conflicts?.Count > 0)
                        row["why"] = (certain ? "" : $"Not known: the base has not what these edits made by hand are on, and the layout's own operations may make it. Opening it tells (simulean_layout action=open name='{l.Name}'): ") +
                                     string.Join(" ", LayoutArrange.Capped(conflicts, 5, $"simulean_layout action=open name='{l.Name}'"));
                    layouts.Add(row);
                }
                catch (ArgumentException e) { problems.Add(e.Message); }
            return new { scene = path, open = open?.name ?? LayoutFiles.BaseName, layouts, warnings = problems };
        }

        private static object LayoutRead(string path, string name)
        {
            var l = LayoutFiles.Read(path, name);
            return new { name = l.Name, note = l.Note, file = LayoutFiles.PathOf(path, l.Name), operations = l.Operations, byHand = l.ByHand };
        }

        private static object LayoutSave(string path, string name, string operations, bool append, string note, bool validateOnly, bool force, bool full)
        {
            name = LayoutFiles.CheckName(name);
            if (LayoutReplay.NotReady() is string why) throw new InvalidOperationException("save: " + why);
            if (!validateOnly) RefuseExampleLayout(path);
            string existing = LayoutFiles.Find(path, name);
            if (append && existing == null) throw new ArgumentException($"append: there is no layout '{name}' to add to (layouts: {string.Join(", ", LayoutFiles.Names(path))}).");
            var before = append ? LayoutFiles.Read(path, existing) : null;
            if (!append && !force && !validateOnly && existing != null && LayoutFiles.Read(path, existing).ByHand is JObject hand)
                throw new InvalidOperationException($"save: '{existing}' keeps {SceneEdits.Count(hand)} changes made by hand, which these operations would replace. Add to it " +
                                                    "(append=true), give another name, or pass force=true to lose them.");
            var given = ReadOperations(operations);
            if (given.Count == 0) throw new ArgumentException("operations: give the edits that make the layout from the base, e.g. [{\"op\": \"move\", \"object\": \"Press\", \"x\": 12, \"z\": 4}].");
            // templates written out: the layout does not depend on their tables
            var written = EditTemplates.Expand(given, ModelFolders(path));
            var own = written.Edits.Select(e => e.Operation).ToList();
            return LayoutReplay.OnBase(() =>
            {
                var from = Look();
                var layout = new SceneLayout
                {
                    Name = existing ?? name, Note = string.IsNullOrWhiteSpace(note) ? before?.Note ?? "" : note.Trim(), Base = ModelComparison.Fingerprint(from.Model),
                    Operations = new JArray((before?.Operations ?? new JArray()).Concat(LayoutReplay.Written(own))),
                    ByHand = before?.ByHand,
                };
                var done = LayoutReplay.Replay(layout, added: append ? written.Edits.Select(e => e.Label).ToList() : null);
                LayoutReplay.FixPlaces(layout.Operations, done.Stood);
                done.Warnings.InsertRange(0, written.Warnings);
                foreach (var use in written.Uses.Where(u => u.Save != null))
                    done.Warnings.Add($"save: the template '{use.Save}' is not kept: a layout keeps the edits it writes. Only simulean_apply keeps a template.");
                var to = Look();
                bool replaced = !validateOnly && LayoutFiles.Write(path, layout);
                var answer = Saved(layout, done, from, to, validateOnly ? null : path, full);
                if (validateOnly) answer["note"] = "validateOnly: the layout was not written.";
                if (replaced) answer["replaced"] = true;
                return AgentReply.With(answer, null, done.Warnings);
            });
        }

        // what a save answers, given as operations or shown by the scene; path: the scene's, null when nothing was written
        private static JObject Saved(SceneLayout layout, LayoutReplay.Replayed done, LayoutLook from, LayoutLook to, string path, bool full)
        {
            var answer = Differences(from, to, full);
            answer["layout"] = layout.Name;
            answer["saved"] = path != null;
            if (path != null) answer["file"] = LayoutFiles.PathOf(path, layout.Name);
            answer["edits"] = layout.Operations.Count;
            answer["baked"] = JArray.FromObject(done.Baked);
            answer["refilled"] = JArray.FromObject(done.Refilled);
            done.Warnings.AddRange(LayoutReplay.LeftBeside(from.Places, to.Places).Select(w => LayoutReplay.Named(layout.Name, w)));
            if (from.Same(to))
                done.Warnings.Add("The simulated model is the same as the base's: a run of both gives the same results (nothing that moved is walked, driven or conveyed to).");
            return answer;
        }

        private static object LayoutDiff(string path, string name, string compareTo, bool full)
        {
            var layout = LayoutFiles.Read(path, name);
            var other = compareTo.Length == 0 || string.Equals(compareTo, LayoutFiles.BaseName, StringComparison.OrdinalIgnoreCase) ? null : LayoutFiles.Read(path, compareTo);
            if (LayoutReplay.NotReady() is string why) throw new InvalidOperationException("diff: " + why);
            var warnings = new List<string>();
            LayoutLook LookAt(SceneLayout l) => l == null ? Look() : LayoutReplay.OnBase(() =>
            {
                warnings.AddRange(LayoutReplay.Replay(l).Warnings.Where(w => !warnings.Contains(w)));
                return Look();
            });
            var from = LookAt(other);
            var to = LookAt(layout);
            var answer = Differences(from, to, full);
            answer["from"] = other?.Name ?? LayoutFiles.BaseName;
            answer["to"] = layout.Name;
            return AgentReply.With(answer, null, warnings);
        }

        private static object LayoutBack(string path, bool force)
        {
            if (!(LayoutReplay.Open is var (name, state))) return new { open = LayoutFiles.BaseName, note = "No layout is open: the scene is the base." };
            if (SceneManager.sceneCount > 1) throw new InvalidOperationException("base: other scenes are open beside the model: nothing was changed.");
            if (LayoutReplay.AtWork() is string busy) throw new InvalidOperationException("base: " + busy);
            if (!force && LayoutReplay.Unsaved(state))
                throw new InvalidOperationException($"base: the scene was changed after '{name}' was opened, and going back loses it. Keep the changes as edits of the layout " +
                                                    "(action=save, without operations), or pass force=true to lose them.");
            EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            return new { open = LayoutFiles.BaseName, closed = name };
        }

        // an example's layouts are the repository's: only its maintainer writes them
        private static void RefuseExampleLayout(string path)
        {
            if (!MaintainedExamples.Contains(path) && SimuLeanModels.Examples().FirstOrDefault(x => x.ScenePath == path) is SimuLeanModels.Example ex)
                throw new InvalidOperationException($"{path} is a repository example: its layouts are not written by an agent. Work in a copy (simulean_models " +
                                                    $"action=copy_example example={ex.Name}), or, as its maintainer, open it with action=open example={ex.Name} maintain=true.");
        }

        /// <summary>The study of the scene's model with the layouts named in <paramref name="names"/>, each made on the base and
        /// extracted; counted before the first is made. Without explicit scenarios they are the levels of its first factor.</summary>
        private static Study LayoutStudy(StudySpec spec, string root, string names, List<string> warnings, SceneProblems laid = null)
        {
            string path = SceneManager.GetActiveScene().path;
            if (LayoutReplay.NotReady() is string why) throw new InvalidOperationException("layouts: " + why);
            var factors = StudyInputs.FactorsOf(spec.Factors);
            if (factors.Any(f => f.Item1 == Study.LayoutFactor)) throw new ArgumentException("factors: name the layouts in layouts= only.");
            var asked = names.Trim().Equals("all", StringComparison.OrdinalIgnoreCase)
                ? new[] { LayoutFiles.BaseName }.Concat(LayoutFiles.Names(path)).ToList()
                : names.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(n => n.Trim()).Where(n => n.Length > 0)
                       .Select(n => string.Equals(n, LayoutFiles.BaseName, StringComparison.OrdinalIgnoreCase) ? LayoutFiles.BaseName : LayoutFiles.Read(path, n).Name).Distinct().ToList();
            // explicit scenarios name the layouts they run (an empty list is none, as the study reads it)
            string scenarios = (spec.Scenarios ?? "").Trim();
            bool listed = scenarios.Length > 0 && scenarios != "[]" && scenarios != "{}";
            if (listed)
            {
                var named = LayoutsNamedIn(scenarios);
                var unused = asked.Where(n => n != LayoutFiles.BaseName && !named.Contains(n)).ToList();
                bool all = names.Trim().Equals("all", StringComparison.OrdinalIgnoreCase);
                if (unused.Count > 0 && (!all || named.All(n => n == LayoutFiles.BaseName)))
                    throw new ArgumentException($"layouts: no scenario runs {string.Join(", ", unused.Select(n => $"'{n}'"))}. A scenario names its layout: " +
                                                $"{{\"name\": \"A\", \"layout\": \"{unused[0]}\"}} (without it, the base).");
                asked = asked.Except(unused).ToList();
            }
            GameObject Root() => string.IsNullOrEmpty(root) ? null : FindObject(root);
            var study = SceneStudy.Of(Root());
            if (!listed)
            {
                // the size, before anything is made: what a layout lacks can only make it smaller
                var size = new Study(study.Model) { Replications = Math.Max(1, spec.Replications), Design = StudyDesign.Parse(spec.Design) };
                if (spec.MaxScenarios > 0) size.MaxScenarios = spec.MaxScenarios;
                if (spec.MaxRuns > 0) size.MaxRuns = spec.MaxRuns;
                size.Factor(Study.LayoutFactor, asked.ToArray());
                foreach (var (factor, levels) in factors) size.Factor(factor, levels);
                if (size.SizeProblem() is string large) throw new ArgumentException(large);
            }
            foreach (var made in LayoutExperiments.Models(asked, root, warnings, laid)) study.Layout(made.Key, made.Value);
            if (!listed) study.Factor(Study.LayoutFactor, asked.ToArray());
            return study;
        }

        // the layouts that the scenarios of a study name, as [{"layout": …}, …] or {"A": {"layout": …}, …}
        private static HashSet<string> LayoutsNamedIn(string scenarios)
        {
            object json;
            try { json = SimuLean.Data.MiniJson.Parse(scenarios); }
            catch (FormatException e) { throw new ArgumentException($"scenarios: not JSON ({e.Message})."); }
            var each = json is List<object> list ? list : json is Dictionary<string, object> byName ? byName.Values.ToList() : new List<object>();
            return new HashSet<string>(each.OfType<Dictionary<string, object>>().Select(s => s.TryGetValue(Study.LayoutFactor, out object v) ? (v as string ?? "").Trim() : LayoutFiles.BaseName),
                                       StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>A scene as a layout is compared: its model, where things stand and what validation says of it.</summary>
        private sealed class LayoutLook
        {
            public SimulationConfig Model;
            public List<LayoutReplay.Place> Places;
            public List<string> Problems;
            /// <summary>What <c>simulean_model section=layout</c> finds and validation does not say.</summary>
            public List<LayoutCheck.Problem> OnTheFloor;
            public bool Same(LayoutLook other) => ModelComparison.Fingerprint(Model) == ModelComparison.Fingerprint(other.Model);
        }

        private static LayoutLook Look()
        {
            JObject said;
            // what the model logs of itself is in what validation answers: the command that looks does not say it again as its own
            using (var apart = new AgentReply.LogCapture())
            using (apart.Enter(detached: true))
                said = AgentReply.Run(() => Validate());
            var layout = LayoutCheck.Of();
            return new LayoutLook
            {
                OnTheFloor = LayoutCheck.Check(layout, LayoutCheck.DefaultAisle).Where(p => p.Kind != LayoutCheck.ProblemKind.Overlap).ToList(),
                Places = LayoutReplay.Places(layout), Model = SceneStudy.ModelOf(),
                Problems = new[] { "errors", "warnings", "info" }.SelectMany(k => said[k] as JArray ?? new JArray()).Select(x => (string)x).ToList(),
            };
        }

        private static JObject Differences(LayoutLook from, LayoutLook to, bool full)
        {
            JArray Told(List<string> lines)
            {
                var told = new JArray(lines.Take(full ? int.MaxValue : MaxDifferences).Cast<object>().ToArray());
                if (told.Count < lines.Count) told.Add($"... and {lines.Count - told.Count} more (detail=full)");
                return told;
            }
            var changes = ModelComparison.Changes(from.Model, to.Model).Select(c => c.ToString()).ToList();
            // the same problem of the same objects is the base's, also when its metres are others now
            string Key(LayoutCheck.Problem p) => p.Kind + "|" + string.Join("|", p.Objects);
            var had = new HashSet<string>(from.OnTheFloor.Select(Key));
            var problems = to.Problems.Except(from.Problems).Concat(to.OnTheFloor.Where(p => !had.Contains(Key(p))).Select(p => p.Text)).ToList();
            return new JObject
            {
                ["moved"] = Told(LayoutReplay.Moves(from.Places, to.Places)),
                ["modelDiffers"] = changes.Count > 0,
                ["modelChanges"] = Told(changes),
                ["newProblems"] = Told(problems),
            };
        }
    }
}
