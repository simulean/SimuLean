using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Model management for agents: <c>simulean_models</c> lists, creates, opens, duplicates and renames the
    /// project's models and copies examples into new ones; <c>simulean_card</c> reads and writes a model's card (what it
    /// represents, its KPIs, the parameters worth varying, the assumptions). Both go through <see cref="SimuLeanModels"/>,
    /// as the SimuLean window's Models tab does. A command that would replace the open scene refuses while a scene has
    /// unsaved changes (there is no save prompt for an agent). <c>action=save</c> saves the
    /// open model only when it is one of the project's models <b>and</b> the commands created or opened it in this editor
    /// session (<see cref="AgentScenes"/>): the folder alone does not say whose the changes are — a user's own model edited by
    /// hand is in the same folder —, and an example, the neutral scene or any other scene is never saved by an agent.
    /// </summary>
    public static partial class SimuLeanCommands
    {
        [CliCommand("simulean_models", "The project's models (one folder each under the models folder: scene, model card, data) " +
                                       "and the example scenes. action: list (default: the examples, then the models, a line each; detail=full: the whole description, the scene and the copies), new (a folder of that name that holds no model yet, " +
                                       "e.g. its data, is used as it is), open, duplicate, " +
                                       "rename, copy_example (an example is never opened itself: it is copied into a new model, " +
                                       "whose card names it, with its own copies of the example folder's assets — never written back over " +
                                       "the example), save (the open model, when these commands created or opened it in this " +
                                       "editor session; never an example or another scene), discard (the open model as it was last saved: its unsaved changes are lost; " +
                                       "only a model save would save), delete (a model that new, duplicate, copy_example or import made in this editor session and nobody else has touched since, to the system's trash; any other is refused), neutral (back to the project's neutral scene when done). " +
                                       "export (a copy of the model, as it is saved, in one .simulean file, to send it), import (such a file as a new model with the name of the file; one that brings code is " +
                                       "for a person to open), " +
                                       "An example's maintainer opens the example itself with action=open example=<name> maintain=true; " +
                                       "save then saves it in place (only an example opened so in this editor session). " +
                                       "Opening refuses while a scene has unsaved changes.", Tags = new[] { Tag })]
        public static object Models(
            [CliArg("action", "list | new | open | duplicate | rename | copy_example | export | import | save | discard (the open model back to its last save; the unsaved changes are lost) | delete (one that these commands made, closed) | neutral (open the project's neutral scene, alone, to leave the editor clean; refused while a scene has unsaved changes).")] string action = "list",
            [CliArg("model", "The model (new: its name; open / duplicate / rename / delete: an existing model's name; save: empty = the open one, else it must be the open one).")] string model = "",
            [CliArg("newName", "duplicate / rename / copy_example: the new name (duplicate, copy_example: empty = a free numbered name).")] string newName = "",
            [CliArg("example", "copy_example: the example (its name, as list gives it, or its scene path); open with maintain=true: the example opened itself.")] string example = "",
            [CliArg("open", "new / duplicate / copy_example: open the model afterwards.")] bool open = true,
            [CliArg("timeUnit", "new: the model's time unit — s (the default), min, h, d, or the seconds per unit (e.g. 60). Every time of the model (delays, horizon, warm-up) is in it.")] string timeUnit = "",
            [CliArg("horizon", "new: the run length (the clock's maxTime) in that unit (-1 = the clock's default; the answer gives it).")] double horizon = -1,
            [CliArg("seed", "new: a fixed model seed (the clock's seed mode Fixed with this seed: every run of the scene is reproducible; -1 = a new seed each run, the default).")] int seed = -1,
            [CliArg("warmup", "new: the warm-up in the model's time unit (statistics are reset then; -1 = none).")] double warmup = -1,
            [CliArg("maintain", "open with example=: open the example scene itself, to maintain it (its changes are the repository's example: " +
                                "save writes them in place). Default false: an example is copied (copy_example), never opened.")] bool maintain = false,
            [CliArg("detail", "list: 'summary' (the default) or 'full'.")] string detail = "",
            [CliArg("file", "export: the .simulean file to write (never over another); import: the one to bring in. Absolute, or relative to the project.")] string file = "")
            => AgentReply.Of(() => (action ?? "").Trim().ToLowerInvariant() is var a && (a == "export" || a == "import")
                ? ModelFileOf(a, model, file, open)
                : !string.IsNullOrWhiteSpace(file) ? throw new ArgumentException("file: taken with action=export and import only.")
                : ModelsOf(a, model, newName, example, open, timeUnit, horizon, seed, warmup, maintain, detail));

        /// <summary>A model as one file (<see cref="ModelFile"/>). Whether to trust another person's code is a person's to say, so a
        /// file that brings some is refused here, and so is one that would start or reach something by itself.</summary>
        private static object ModelFileOf(string action, string name, string file, bool open)
        {
            if (string.IsNullOrWhiteSpace(file)) throw new ArgumentException($"file: {action} needs the .{ModelFile.Extension} file.");
            string path = System.IO.Path.GetFullPath(System.IO.Path.Combine(ResultsOutput.ProjectRoot, file.Trim())), said = path.Replace('\\', '/');
            if (action == "export")
            {
                var m = SimuLeanModels.Get(name);
                if (!path.EndsWith("." + ModelFile.Extension, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException($"file: a model's file ends in .{ModelFile.Extension}.");
                if (System.IO.File.Exists(path)) throw new ArgumentException($"file: {said} exists already: give another name.");
                if (!System.IO.Directory.Exists(System.IO.Path.GetDirectoryName(path))) throw new ArgumentException($"file: there is no folder {System.IO.Path.GetDirectoryName(path).Replace('\\', '/')}.");
                var scene = SceneManager.GetSceneByPath(m.ScenePath);
                if (scene.IsValid() && scene.isDirty) throw new InvalidOperationException($"export: '{m.Name}' has unsaved changes, and the file takes it as it is saved: action=save first.");
                var c = ModelFile.Export(m, path);
                var warnings = c.LeftOut.Select(l => "Not in the file: " + l).ToList();
                if (c.SavedResults > 0) warnings.Add($"Not in the file: its {c.SavedResults} saved results.");
                return new { exported = m.Name, file = said, packs = c.Packs, alsoTaken = c.Pieces.Keys.Concat(c.Rules).ToList(), warnings };
            }
            if (!string.IsNullOrWhiteSpace(name)) throw new ArgumentException("model: import gives the model the name of the file (or the first free numbered one); rename it afterwards.");
            if (open) RefuseUnsaved("import");
            using (var incoming = ModelFile.Read(path))
            {
                if (incoming.Code.Count > 0)
                    throw new InvalidOperationException($"import: '{incoming.Title}' brings code that another person wrote ({string.Join(", ", incoming.Code)}): nothing was opened. " +
                                                        "Ask the user to open it, if they trust who sent it: SimuLean ▸ Open Model File….");
                if (incoming.Does.Count > 0)
                    throw new InvalidOperationException($"import: '{incoming.Title}' does more than a simulation on this computer ({string.Join("; ", incoming.Does)}): nothing was opened. " +
                                                        "Ask the user to open it, if they trust who sent it: SimuLean ▸ Open Model File….");
                var warnings = incoming.TakenOut.Select(t => "Taken out of it: " + t + ".").ToList();
                if (incoming.IsNewer) warnings.Add(SimuLeanWindow.NewerText(incoming).Replace("\n\n", " "));
                warnings.AddRange(incoming.OldNames);
                if (SimuLeanWindow.CodeText(incoming) is string other) warnings.Add(other.Replace("\n", " "));
                if (MissingPacksWarning(incoming.Name, incoming.MissingPacks) is string lacks) warnings.Add(lacks);
                var made = ModelFile.Bring(incoming, open);
                RecordAgentScene(made.ScenePath);
                AgentModels.Made(made, new HashSet<string>());
                if (SimuLeanWindow.NameText(incoming, made.Name).Trim() is var named && named.Length > 0) warnings.Add(named);
                return new { created = ModelSummary(made), sentAs = incoming.Name, opened = open, author = incoming.Author, madeWith = incoming.MadeWith, warnings };
            }
        }

        /// <summary>Seconds per model time unit from <c>s</c>, <c>min</c>, <c>h</c>, <c>d</c> (and their long forms) or a number of
        /// seconds; empty = 1 (a new model runs in seconds, which nothing else said).</summary>
        internal static double TimeUnitSeconds(string unit)
        {
            string u = (unit ?? "").Trim().ToLowerInvariant();
            switch (u)
            {
                case "": case "s": case "sec": case "second": case "seconds": return 1;
                case "min": case "m": case "minute": case "minutes": return 60;
                case "h": case "hr": case "hour": case "hours": return 3600;
                case "d": case "day": case "days": return 86400;
            }
            if (double.TryParse(u, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double x) && x > 0) return x;
            throw new ArgumentException($"timeUnit: '{unit}' is not s, min, h, d or a number of seconds per unit.");
        }

        /// <summary>The time unit (seconds per unit) and, with <paramref name="horizon"/> ≥ 0, the horizon of the clock of
        /// <paramref name="scene"/>; returns its horizon (0 without a clock).</summary>
        internal static double SetClock(Scene scene, double secondsPerUnit, double horizon)
        {
            UnitySimClock clock = null;
            foreach (var go in scene.GetRootGameObjects()) clock = clock ?? go.GetComponentInChildren<UnitySimClock>(true);
            return SetClock(clock, secondsPerUnit, horizon);
        }

        /// <summary>See <see cref="SetClock(Scene, double, double)"/>, on that clock.</summary>
        internal static double SetClock(UnitySimClock clock, double secondsPerUnit, double horizon)
        {
            if (clock == null) return 0;
            clock.TimeUnitSeconds = secondsPerUnit;
            if (horizon >= 0) clock.MaxTime = horizon;
            UnityEditor.EditorUtility.SetDirty(clock);
            return clock.MaxTime;
        }

        /// <summary>The seed and warm-up of a new model's clock:
        /// <paramref name="seed"/> ≥ 0 = Fixed mode with that seed, <paramref name="warmup"/> ≥ 0 = the warm-up; -1 = unchanged.</summary>
        internal static void SetClockRun(Scene scene, int seed, double warmup)
        {
            UnitySimClock clock = null;
            foreach (var go in scene.GetRootGameObjects()) clock = clock ?? go.GetComponentInChildren<UnitySimClock>(true);
            SetClockRun(clock, seed, warmup);
        }

        /// <summary>See <see cref="SetClockRun(Scene, int, double)"/>, on that clock.</summary>
        internal static void SetClockRun(UnitySimClock clock, int seed, double warmup)
        {
            if (clock == null) return;
            if (seed >= 0) clock.UseFixedSeed(seed);
            if (warmup >= 0) clock.WarmupTime = warmup;
            UnityEditor.EditorUtility.SetDirty(clock);
        }

        private static object ModelsOf(string action, string name, string newName, string example, bool open, string timeUnit = "", double horizon = -1,
                                       int seed = -1, double warmup = -1, bool maintain = false, string detail = "")
        {
            string d = (detail ?? "").Trim().ToLowerInvariant();
            if (d.Length > 0 && d != "full" && d != "summary") throw new ArgumentException($"detail: '{detail}' is not summary or full.");
            if (d.Length > 0 && action.Length > 0 && action != "list") throw new ArgumentException("detail: taken with action=list only.");
            if (maintain && action != "open")
                throw new ArgumentException("maintain=true opens an example itself: give action=open example=<name> (an example is never " +
                                            "copied, saved or renamed through maintain; save saves the example opened so).");
            if (action == "open" && !string.IsNullOrWhiteSpace(example))
                return OpenExample(example, name, maintain);
            if (action != "new" && (!string.IsNullOrWhiteSpace(timeUnit) || horizon >= 0 || seed >= 0 || warmup >= 0))
                throw new ArgumentException("timeUnit / horizon / seed / warmup apply to action=new only (an existing model: simulean_set object=SimClock " +
                                            "key=timeUnitSeconds / maxTime / seed with seedMode = Fixed / warmupTime).");
            if (seed < -1) throw new ArgumentException($"seed: {seed} — a seed ≥ 0 (-1 = a new seed each run).");
            if (warmup < -1) throw new ArgumentException($"warmup: {warmup} — a time ≥ 0 (-1 = none).");
            switch (action)
            {
                case "":
                case "list":
                    if (d != "full") return ShortList();
                    return new
                    {
                        modelsFolder = SimuLeanModels.ModelsFolder,
                        open = SceneManager.GetActiveScene().path,
                        models = SimuLeanModels.List().Select(ModelSummary).ToList(),
                        examples = SimuLeanModels.ExamplesWithNotInstalled().Select(e => new
                        {
                            missingPacks = e.MissingPacks.Count > 0 ? e.MissingPacks : null,
                            name = e.Name, scene = e.ScenePath, category = e.Category, displayName = e.DisplayName, description = e.Description,
                            copies = SimuLeanModels.CopiesOf(e.ScenePath).Select(m => m.Name).ToList(),
                        }).ToList(),
                    };
                case "new":
                {
                    if (open) RefuseUnsaved("new");
                    double unit = TimeUnitSeconds(timeUnit);
                    double maxTime = 0;
                    var there = FilesThere(name);
                    var made = SimuLeanModels.Create(name, open, "", scene =>
                    {
                        maxTime = SetClock(scene, unit, horizon);
                        SetClockRun(scene, seed, warmup);
                    });
                    RecordAgentScene(made.ScenePath);
                    AgentModels.Made(made, there);
                    return new
                    {
                        created = ModelSummary(made), opened = open,
                        settings = new
                        {
                            timeUnit = SimuLean.Results.ResultMetrics.TimeUnitName(unit), secondsPerTimeUnit = unit, horizon = maxTime,
                            seed = seed >= 0 ? (object)seed : "a new one each run in Play (seed=N fixes one); headless runs and studies use seeds 1..N (their seed= argument)",
                            warmup = warmup > 0 ? (object)warmup : "none (0: statistics from t = 0)",
                            note = "Every time of the model (delays, arrivals, horizon, warm-up) is in this unit; simulean_validate echoes the settings.",
                        },
                    };
                }
                case "open":
                {
                    var m = SimuLeanModels.Get(name);
                    RefuseUnsaved("open");
                    SimuLeanModels.Open(m);
                    RecordAgentScene(m.ScenePath);
                    return new { opened = ModelSummary(SimuLeanModels.Get(m.Name)) };   // read again: opening a scene unloads the card read before
                }
                case "duplicate":
                {
                    var m = SimuLeanModels.Get(name);
                    if (open) RefuseUnsaved("duplicate");
                    var there = FilesThere(newName);
                    var copy = SimuLeanModels.Duplicate(m, newName, open);
                    RecordAgentScene(copy.ScenePath);
                    AgentModels.Made(copy, there);
                    return new { created = ModelSummary(copy), from = m.Name, opened = open };
                }
                case "rename":
                {
                    var m = SimuLeanModels.Get(name);
                    string before = m.ScenePath;
                    var follow = AgentModels.Renaming(m);
                    var renamed = SimuLeanModels.Rename(m, newName);
                    follow(renamed);
                    if (AgentScenes.Contains(before)) { ForgetAgentScene(before); RecordAgentScene(renamed.ScenePath); }
                    return new { renamed = ModelSummary(renamed), from = m.Name };
                }
                case "copy_example":
                {
                    var e = ExampleNamed(example);
                    // the copy's name comes in either; two that differ are a slip
                    if (string.IsNullOrWhiteSpace(name)) name = newName;
                    else if (!string.IsNullOrWhiteSpace(newName) && newName.Trim() != name.Trim())
                        throw new ArgumentException($"copy_example: model '{name}' and newName '{newName}' are two names for one copy; give one.");
                    if (open) RefuseUnsaved("copy_example");
                    var copies = SimuLeanModels.CopiesOf(e.ScenePath).Select(m => m.Name).ToList();
                    var there = FilesThere(string.IsNullOrWhiteSpace(name) ? SimuLeanModels.FreeName(e.Name) : name);
                    var made = SimuLeanModels.CopyExample(e.ScenePath, string.IsNullOrWhiteSpace(name) ? null : name, open, out var own);
                    RecordAgentScene(made.ScenePath);
                    AgentModels.Made(made, there);
                    var warnings = new List<string>();
                    if (MissingPacksWarning(e.Name, e.MissingPacks) is string lacks) warnings.Add(lacks);
                    if (copies.Count > 0)
                        warnings.Add($"There were already copies of {e.Name} ({string.Join(", ", copies)}): open one with action=open instead of copying again.");
                    if (own.Count > 0)
                        warnings.Add($"The copy has its own copies of {own.Count} asset{(own.Count == 1 ? "" : "s")} of the example's folder that its scene " +
                                     $"uses ({string.Join(", ", own.Take(5))}{(own.Count > 5 ? ", …" : "")}), with new GUIDs: never write its scene back over " +
                                     $"the example (the example would point at assets it does not have). To change the example itself: " +
                                     $"action=open example={e.Name} maintain=true.");
                    return new { created = ModelSummary(made), example = e.ScenePath, opened = open, warnings };
                }
                case "save":
                    return SaveModel(name);
                case "discard":
                    return DiscardModel(name);
                case "delete":
                    return DeleteModel(name, example);
                case "neutral":
                {
                    string r = SimuLean.Unity.Editor.SimuLeanTestRunner.OpenNeutral();
                    if (r != "opened") throw new InvalidOperationException("neutral: " + r + " — save the model (action=save) or undo its changes first.");
                    return new { opened = SceneManager.GetActiveScene().path };
                }
                default:
                    throw new ArgumentException($"action: '{action}' is not one of list, new, open, duplicate, rename, copy_example, export, import, save, discard, delete, neutral.");
            }
        }

        /// <summary>The example named <paramref name="example"/> (its name, any case, or its scene path), or an error listing them. A scene of the tests
        /// is found by its path alone: no list names it.</summary>
        internal static SimuLeanModels.Example ExampleNamed(string example)
        {
            var examples = SimuLeanModels.Examples();
            string key = (example ?? "").Trim();
            var away = SimuLeanModels.ExamplesWithNotInstalled().FirstOrDefault(x => !x.InProject
                && (x.ScenePath == key || string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase)));
            if (away != null)
                throw new ArgumentException($"example: {away.Name} needs {PackInstaller.NameWithSize(away.MissingPacks)}, not installed: " +
                                            string.Join(", then ", away.MissingPacks.Select(p => $"simulean_packs action=install pack={p}")) + ".");
            return examples.FirstOrDefault(x => x.ScenePath == key)
                   ?? examples.FirstOrDefault(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase))
                   ?? TestScene(key)
                   ?? throw new ArgumentException($"example: no example '{example}' (examples: {string.Join(", ", examples.Select(x => x.Name))}).");
        }

        private static SimuLeanModels.Example TestScene(string path)
            => path.StartsWith(SimuLeanModels.TestScenesFolder + "/", StringComparison.Ordinal) && System.IO.File.Exists(path)
                ? new SimuLeanModels.Example { Name = System.IO.Path.GetFileNameWithoutExtension(path), ScenePath = path, Category = "Tests", MissingPacks = SimuLeanModels.MissingPacksOf(path) }
                : null;

        /// <summary><c>action=open example=… maintain=true</c>: the example scene itself opened, for its maintainer, and recorded
        /// (<see cref="MaintainedExamples"/>) so <c>action=save</c> may save it in place. Without maintain the default protection
        /// answers how to work on a copy.</summary>
        private static object OpenExample(string example, string model, bool maintain)
        {
            if (!string.IsNullOrWhiteSpace(model))
                throw new ArgumentException("open: give model= (a project model) or example= with maintain=true (an example itself), not both.");
            var e = ExampleNamed(example);
            if (!maintain)
                throw new ArgumentException($"open: an example is never opened itself — copy it into a model of your own with action=copy_example " +
                                            $"example={e.Name}. Only the example's maintainer opens it in place: action=open example={e.Name} maintain=true.");
            RefuseUnsaved("open");
            EditorSceneManager.OpenScene(e.ScenePath, OpenSceneMode.Single);
            RecordMaintainedExample(e.ScenePath);
            return new
            {
                opened = new { example = e.Name, scene = e.ScenePath, displayName = e.DisplayName, category = e.Category },
                maintain = true,
                warnings = new[] { $"{e.ScenePath} is a repository example, opened in place: action=save writes your changes into it. " +
                                   "Leave it with action=neutral when done." },
            };
        }

        /// <summary>The warning for a command that made the first change of an example opened another way than
        /// <c>maintain=true</c>: <c>action=save</c> refuses it at the end, when the edits would have to be made again. Null otherwise.</summary>
        internal static string UnsavedExampleWarning()
        {
            string path = SceneManager.GetActiveScene().path;
            if (string.IsNullOrEmpty(path) || MaintainedExamples.Contains(path)) return null;
            var ex = SimuLeanModels.Examples().FirstOrDefault(x => x.ScenePath == path);
            return ex == null ? null
                : $"{path} is a repository example that was not opened with maintain=true: simulean_models action=save will refuse these changes. " +
                  $"Work in a copy (action=copy_example example={ex.Name}) or, as its maintainer, open it with action=open example={ex.Name} maintain=true before editing.";
        }

        private const string MaintainedExamplesKey = "SimuLean.MaintainedExamples";

        /// <summary>The example scenes opened with <c>maintain=true</c> in this editor session (kept across domain reloads,
        /// cleared when the editor closes): the only examples <c>action=save</c> saves.</summary>
        internal static HashSet<string> MaintainedExamples
            => new HashSet<string>((UnityEditor.SessionState.GetString(MaintainedExamplesKey, "") ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));

        internal static void RecordMaintainedExample(string scenePath)
        {
            var set = MaintainedExamples;
            if (set.Add(scenePath)) UnityEditor.SessionState.SetString(MaintainedExamplesKey, string.Join("|", set));
        }

        [CliCommand("simulean_card","A model's card: what the model represents, the KPIs that matter, the parameters worth " +
                                     "varying, the assumptions, plus its name, description, author, dates and the example it was " +
                                     "copied from. No field = the whole card; field + value = set it (displayName, description, " +
                                     "author, represents, kpis, parameters, assumptions; append=true adds the value after the field's text). Read it when you start on a model; " +
                                     "write what you learn. scripts (the open model): its choice rules (owner, setting, Why, reads, " +
                                     "parameters) and its decisions by rung of the ladder field / expression / query / reaction / rule. templates: the " +
                                     "simulean_apply templates kept with it, what each made and when.", Tags = new[] { Tag })]
        public static object Card(
            [CliArg("field", "The field to set (empty = read the card).")] string field = "",
            [CliArg("value", "Its new text (with field).")] string value = "",
            [CliArg("model", "The model (empty = the open scene's).")] string model = "",
            [CliArg("append", "With field + value: add the value after the field's text (a new line) instead of replacing it.")] bool append = false)
            => AgentReply.Of(() =>
            {
                SimuLeanModelCard card;
                string where;
                if (!string.IsNullOrWhiteSpace(model))
                {
                    var m = SimuLeanModels.Get(model);
                    card = m.Card ?? throw new ArgumentException($"model: '{m.Name}' has no card ({m.CardPath}).");
                    where = m.ScenePath;
                }
                else
                {
                    where = SceneManager.GetActiveScene().path;
                    card = SimuLeanModels.CardOf(where);
                    if (card == null)
                        throw new ArgumentException($"The open scene ({(string.IsNullOrEmpty(where) ? "untitled" : where)}) has no model card: it is not one of " +
                                                    "the project's models. Name a model with model=<name> (simulean_models lists them), make one with " +
                                                    "simulean_models action=new, or copy an example with action=copy_example.");
                }
                // the text an overwrite replaced, so it is never lost unseen (the card keeps no history)
                string previous = null;
                if (!string.IsNullOrWhiteSpace(field))
                {
                    string name = SimuLeanModels.WritableFields.FirstOrDefault(w => string.Equals(w, field.Trim(), StringComparison.OrdinalIgnoreCase));
                    previous = name != null ? card.Get(name) ?? "" : null;
                    // append: the new text after the old one, so a note adds to a field instead of replacing what is there
                    string text = append && !string.IsNullOrWhiteSpace(previous) ? previous.TrimEnd() + "\n" + (value ?? "") : value;
                    SimuLeanModels.SetCardField(card, field, text);
                }
                return new
                {
                    scene = where, card = card.ToDictionary(), field = string.IsNullOrWhiteSpace(field) ? null : field.Trim(), previous,
                    scripts = CardScripts(where), templates = TemplateRecords.Of(card),
                };
            });

        /// <summary>
        /// The card's <c>scripts</c>: the model's choice rules — where each is used, its label, Why, reads and
        /// parameters — and how many of its decisions each rung of the escalation ladder makes (<see cref="SimuLean.Logic.LogicReport.Scripts"/>),
        /// read from the scene's model. Only for the open scene (another model's scene is not loaded): else a note. Also the
        /// card inspector's <i>Scripts / Logic</i> section (<see cref="SimuLeanModelCardEditor"/>); <paramref name="root"/> = the
        /// model's root (null = the scene's model).
        /// </summary>
        internal static object CardScripts(string scenePath, UnityEngine.GameObject root = null)
        {
            if (string.IsNullOrEmpty(scenePath) || scenePath != SceneManager.GetActiveScene().path)
                return new Dictionary<string, object> { ["note"] = "open the model (simulean_models action=open) to list its scripted logic" };
            SimuLean.Serialization.SimulationConfig model;
            try { model = SceneStudy.ModelOf(root); }
            catch (Exception e) { return new Dictionary<string, object> { ["note"] = "the scene's model could not be read: " + e.Message }; }
            return SimuLean.Logic.ModelLogic.Of(model).Scripts();
        }

        /// <summary>The <c>info</c> block of <c>simulean_model</c>: the open scene's model card, else null.</summary>
        internal static Dictionary<string, string> CardInfo()
        {
            var card = SimuLeanModels.CardOf(SceneManager.GetActiveScene().path);
            return card != null ? card.ToDictionary() : null;
        }

        // what a folder of that name holds before a model is made in it
        private static List<string> FilesThere(string name)
            => string.IsNullOrWhiteSpace(name) || name.IndexOfAny("/\\.<>:|?*\"".ToCharArray()) >= 0 ? new List<string>()   // (not a model's name: refused next)
                : AgentModels.Look(SimuLeanModels.ModelsFolder + "/" + name.Trim()).Keys.ToList();

        // enough to choose one; the examples first, since a project has few models of its own at the start
        private static object ShortList() => new
        {
            modelsFolder = SimuLeanModels.ModelsFolder,
            open = SceneManager.GetActiveScene().path,
            examples = SimuLeanModels.ExamplesWithNotInstalled().Select(e => Row(e.Name, e.DisplayName, e.Description, e.Category,
                e.MissingPacks.Count > 0 ? e.MissingPacks : null, SimuLeanModels.CopiesOf(e.ScenePath).Count)).ToList(),
            models = SimuLeanModels.List().Select(m => Row(m.Name, m.DisplayName, m.Description)).ToList(),
            note = "The start of each description: detail=full gives all of it, the scenes, the dates and the names of the copies.",
        };

        private static Dictionary<string, object> Row(string name, string title, string description, string category = null, List<string> missingPacks = null, int copies = 0)
        {
            var row = new Dictionary<string, object> { ["name"] = name };
            if (category != null) row["category"] = category;
            if (title != name && title != name.Replace('_', ' ')) row["displayName"] = title;
            if (!string.IsNullOrWhiteSpace(description)) row["description"] = Start(description);
            if (missingPacks != null) row["missingPacks"] = missingPacks;
            if (copies > 0) row["copies"] = copies;
            return row;
        }

        /// <summary>The first sentence of <paramref name="text"/>, cut at a word when it is long.</summary>
        internal static string Start(string text, int longest = 160)
        {
            string line = (text ?? "").Trim().Split('\n')[0].TrimEnd();
            var end = System.Text.RegularExpressions.Regex.Match(line, @"[.!?](?=\s+\p{Lu})");   // not "1 L. of", "e.g. a"
            if (end.Success) line = line.Substring(0, end.Index + 1);
            if (line.Length <= longest) return line;
            int space = line.LastIndexOf(' ', longest - 1);
            return line.Substring(0, space > 0 ? space : longest - 1).TrimEnd(' ', ',', ';', ':') + "…";
        }

        /// <summary>Moves to the system's trash a model that these commands made (<see cref="AgentModels"/>), whole and closed.</summary>
        private static object DeleteModel(string name, string example)
        {
            if (!string.IsNullOrWhiteSpace(example)) throw new ArgumentException("delete: an example is never deleted; give model=, one that these commands made.");
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("delete: give model=, the name of the model to delete.");
            var m = SimuLeanModels.Get(name);
            // two models may have one title: only the name of its folder says which
            if (!string.Equals(m.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"delete: '{name.Trim()}' is the title of the model '{m.Name}': nothing was deleted. Give its name.");
            if (AgentModels.NotOurs(m) is string why) throw new InvalidOperationException("delete: " + why);
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (!s.path.StartsWith(m.Folder + "/", StringComparison.OrdinalIgnoreCase)) continue;
                throw new InvalidOperationException(s.isDirty
                    ? $"delete: '{m.Name}' is open and has unsaved changes: nothing was deleted. If they are yours to lose: action=discard, then action=neutral, and delete it."
                    : $"delete: '{m.Name}' is open: nothing was deleted. Close it first (action=neutral).");
            }
            var users = SimuLeanModels.UsersOf(m);
            if (users.Count > 0)
                throw new InvalidOperationException($"delete: {string.Join(", ", users.Take(5).Select(u => $"'{u}'"))}{(users.Count > 5 ? ", …" : "")} {(users.Count == 1 ? "uses" : "use")} files of '{m.Name}': nothing was deleted.");
            string guid = UnityEditor.AssetDatabase.AssetPathToGUID(m.ScenePath), results = ResultsOutput.Folder(ResultsOutput.ProjectRoot, m.Name);
            bool own = System.IO.Path.GetFileName(results) == m.Name && System.IO.Directory.Exists(results);
            SimuLeanModels.Delete(m);
            AgentModels.Forget(guid);
            ForgetAgentScene(m.ScenePath);
            return new { deleted = m.Name, folder = m.Folder, to = "the system's trash", note = own ? $"Its exported results stay in {results.Replace('\\', '/')}." : null };
        }

        private static object ModelSummary(SimuLeanModels.Model m) => new
        {
            name = m.Name, displayName = m.DisplayName, scene = m.ScenePath, description = m.Description,
            modified = m.Modified.ToString(SimuLeanModelCard.DateFormat), copiedFrom = m.CopiedFrom,
        };

        private const string AgentScenesKey = "SimuLean.AgentModelScenes";

        /// <summary>The model scenes <c>simulean_models</c> created, copied or opened in this editor session (kept across domain
        /// reloads, cleared when the editor closes): the ones <c>action=save</c> may save.</summary>
        internal static HashSet<string> AgentScenes
            => new HashSet<string>((UnityEditor.SessionState.GetString(AgentScenesKey, "") ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));

        internal static void RecordAgentScene(string scenePath)
        {
            if (string.IsNullOrEmpty(scenePath)) return;
            var set = AgentScenes;
            if (set.Add(scenePath)) UnityEditor.SessionState.SetString(AgentScenesKey, string.Join("|", set));
        }

        // another model may take the name, and it would not be one of these
        private static void ForgetAgentScene(string scenePath)
        {
            var set = AgentScenes;
            if (set.Remove(scenePath)) UnityEditor.SessionState.SetString(AgentScenesKey, string.Join("|", set));
        }

        /// <summary>Saves the open model (<c>simulean_models action=save</c>): only a project model (not an example, the
        /// neutral scene or another scene) that the commands created, copied or opened in this editor session — else its
        /// changes may be the user's, and the rule is never to save someone else's scene.</summary>
        private static object SaveModel(string name)
        {
            var scene = SceneManager.GetActiveScene();
            string path = scene.path;
            if (LayoutReplay.Open is var (layout, _))
                throw new InvalidOperationException($"save: the layout '{layout}' is open, and saving the scene would make it the base. Keep its " +
                                                    "changes with simulean_layout action=save, then go back (action=base). To change the model itself: simulean_layout action=base force=true " +
                                                    "(what the layout has not saved is lost), make the change there and save.");
            var m = SimuLeanModels.ModelOfScene(path);
            if (m == null && !string.IsNullOrEmpty(path) && (SimuLeanModels.Examples().FirstOrDefault(x => x.ScenePath == path) ?? TestScene(path)) is SimuLeanModels.Example ex)
            {
                // an example: saved only by its maintainer, who opened it in place in this editor session
                if (!string.IsNullOrWhiteSpace(name) && !string.Equals(name.Trim(), ex.Name, StringComparison.OrdinalIgnoreCase) && name.Trim() != path)
                    throw new ArgumentException($"save: '{name}' is not the open example ({ex.Name}); save saves the open one.");
                if (!MaintainedExamples.Contains(path))
                    throw new InvalidOperationException($"save: {path} is a repository example and was not opened with action=open example={ex.Name} " +
                                                        "maintain=true in this editor session, so it is never saved by an agent. Work in a copy " +
                                                        "(action=copy_example), or, as the example's maintainer, open it with maintain=true.");
                if (!scene.isDirty) return new { saved = false, scene = path, example = ex.Name, note = "No unsaved changes." };
                if (!EditorSceneManager.SaveScene(scene))
                    throw new InvalidOperationException($"save: Unity could not save {path}.");
                return new { saved = true, scene = path, example = ex.Name };
            }
            if (m == null)
                throw new InvalidOperationException($"save: the open scene ({(string.IsNullOrEmpty(path) ? "untitled" : path)}) is not one of the " +
                                                    $"project's models ({SimuLeanModels.ModelsFolder}/<Name>/<Name>.unity): an example, the neutral scene " +
                                                    "or another scene is never saved by an agent. Work in a model of your own: simulean_models action=new or copy_example.");
            if (!string.IsNullOrWhiteSpace(name) && SimuLeanModels.Find(name)?.ScenePath != path)
                throw new ArgumentException($"save: '{name}' is not the open model ({m.Name}); save saves the open one (open another with action=open).");
            if (!scene.isDirty) return new { saved = false, scene = path, model = m.Name, note = "No unsaved changes." };
            if (!AgentScenes.Contains(path))
                throw new InvalidOperationException($"save: model '{m.Name}' has unsaved changes, but it was not created or opened through " +
                                                    "simulean_models in this editor session, so they may be someone else's: ask the user to save it. " +
                                                    "(A model opened with simulean_models action=open, which needs it saved first, can then be saved.)");
            if (!EditorSceneManager.SaveScene(scene))
                throw new InvalidOperationException($"save: Unity could not save {path}.");
            return new { saved = true, scene = path, model = m.Name };
        }

        /// <summary>The open model back to its file (<c>simulean_models action=discard</c>): a trial that is not to stay. The
        /// same rule as <see cref="SaveModel"/>: only a project model these commands created or opened in this editor session,
        /// else the changes may be the user's.</summary>
        private static object DiscardModel(string name)
        {
            var scene = SceneManager.GetActiveScene();
            string path = scene.path;
            var m = SimuLeanModels.ModelOfScene(path)
                    ?? throw new InvalidOperationException($"discard: the open scene ({(string.IsNullOrEmpty(path) ? "untitled" : path)}) is not one of the project's models: nothing was discarded.");
            if (!string.IsNullOrWhiteSpace(name) && SimuLeanModels.Find(name)?.ScenePath != path)
                throw new ArgumentException($"discard: '{name}' is not the open model ({m.Name}): nothing was discarded.");
            if (!scene.isDirty) return new { discarded = false, scene = path, model = m.Name, note = "No unsaved changes." };
            if (!AgentScenes.Contains(path))
                throw new InvalidOperationException($"discard: model '{m.Name}' was not created or opened through simulean_models in this editor session, so " +
                                                    "its changes may be someone else's: nothing was discarded.");
            if (SceneManager.sceneCount > 1)
                throw new InvalidOperationException("discard: other scenes are open beside the model: nothing was discarded.");
            var kept = SavedAtOnce.Since(path);
            EditorSceneManager.OpenScene(path, OpenSceneMode.Single);   // from a script it asks nothing: the scene is read from its file
            return new
            {
                discarded = true, scene = path, model = m.Name, note = "The scene is as it was last saved. The model's other files (tables, card, the roads of a map) keep their changes.",
                warnings = kept.Select(k => $"Not brought back: {k} was replaced after the scene was last saved, and the scene uses it as it is now.").ToList(),
            };
        }

        private static void RefuseUnsaved(string action)
        {
            var dirty = SimuLeanTestRunner.ScenesWithUnsavedWork();
            if (dirty.Count > 0)
                throw new InvalidOperationException($"{action}: these scenes have unsaved changes: {string.Join(", ", dirty)}. Save the ones you made (or undo them: action=discard) " +
                                                    "(never save or discard someone else's), then call again; or pass open=false.");
        }
    }
}
