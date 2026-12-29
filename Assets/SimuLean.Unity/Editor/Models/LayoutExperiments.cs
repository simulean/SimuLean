using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Experimentation.Controller;
using SimuLean.Optimization;
using SimuLean.Serialization;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Layouts in an experiment: the models of the layouts it runs, each made on the scene as saved and extracted. The scene is
    /// opened again after each, so an object held from before is gone: the Experimenter is found again by its path.
    /// </summary>
    internal static class LayoutExperiments
    {
        /// <summary>The model of each layout of <paramref name="names"/> (the base is the scene itself), under the object at
        /// <paramref name="root"/> (empty: the scene's own model root). Refused when the scene is not its base as saved.</summary>
        /// <param name="warnings">What making them said, and, without <paramref name="problems"/>, what the scene of each shows
        /// wrong that the base does not.</param>
        /// <param name="problems">Gets the latter, by kind.</param>
        internal static Dictionary<string, SimulationConfig> Models(IEnumerable<string> names, string root, List<string> warnings, SceneProblems problems = null)
        {
            SceneProblems ofBase = null;
            SimulationConfig ofBaseModel = null;
            SceneProblems Look(SimulationConfig model) => SceneProblems.Of(string.IsNullOrEmpty(root) || root == Study.WholeScene ? null : SimuLeanCommands.FindObject(root), model);
            string path = SceneManager.GetActiveScene().path;
            var models = new Dictionary<string, SimulationConfig>(StringComparer.Ordinal);
            foreach (string name in names.Where(n => n != Study.BaseLayout).Distinct())
                models[name] = LayoutReplay.OnBase(() =>
                {
                    ofBaseModel ??= ModelAt(root);
                    ofBase ??= Look(ofBaseModel);
                    var done = LayoutReplay.Replay(LayoutFiles.Read(path, name));
                    // that the base's grid is old is said by the base's own model, where the study runs it
                    warnings.AddRange(done.Warnings.Except(done.OfBase).Where(w => !warnings.Contains(w)));
                    var model = ModelAt(root, toRun: true);
                    if (ValuesChanged(ofBaseModel, model) is string values) warnings.Add(LayoutReplay.Named(name, values));
                    var added = Look(model).AddedTo(ofBase, name);
                    if (problems != null) problems.Add(added);
                    else warnings.AddRange(added.Errors.Concat(added.Warnings));
                    return model;
                });
            return models;
        }

        // the settings that a layout gives other values than the base, beside where things stand: often meant, and part of what is
        // compared. Null when it only moves, adds, removes or connects.
        private static string ValuesChanged(SimulationConfig ofBase, SimulationConfig model)
        {
            var changed = ModelComparison.Changes(ofBase, model).Where(c => c.Before != null && c.After != null)
                .Select(c => (c, m: System.Text.RegularExpressions.Regex.Match(c.Path, @"^(?:Elements|ResourceTeams|Downtimes)\[(.+?)\](?:\.Settings)?\.(.+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                .Where(x => x.m.Success).Select(x => $"{x.m.Groups[1].Value}.{x.m.Groups[2].Value} {x.c.Before} -> {x.c.After}").ToList();
            const int Most = 8;
            return changed.Count == 0 ? null : $"it also changes values: {string.Join(", ", changed.Take(Most))}{(changed.Count > Most ? $" and {changed.Count - Most} more" : "")}. " +
                                               "They are part of what is compared.";
        }

        // an Experimenter without a root takes the whole scene, also when the scene's extractor names one
        private static SimulationConfig ModelAt(string root, bool toRun = false)
        {
            if (root == Study.WholeScene) return (toRun ? SceneExtractor.ExtractForRun() : SceneExtractor.Extract()).Config;
            var at = string.IsNullOrEmpty(root) ? null : SimuLeanCommands.FindObject(root);
            return toRun ? SceneStudy.Of(at).Model : SceneStudy.ModelOf(at);
        }

        /// <summary>The Experimenter as it stands after the models of <paramref name="names"/> were made, and the models.</summary>
        internal static (Experimenter experimenter, Dictionary<string, SimulationConfig> models) ModelsFor(Experimenter experimenter, IEnumerable<string> names, List<string> warnings,
                                                                                                                       SceneProblems problems = null)
        {
            var wanted = names.Where(n => n != Study.BaseLayout).ToList();
            if (wanted.Count == 0) return (experimenter, null);
            string at = SimuLeanCommands.PathOf(experimenter.transform);
            string root = SceneStudy.RootPath(experimenter.ModelRoot);
            var models = Models(wanted, root, warnings, problems);
            return (At(at), models);
        }

        internal static Experimenter At(string path)
        {
            var e = SimuLeanCommands.FindObject(path).GetComponent<Experimenter>();
            return e != null ? e : throw new ArgumentException($"'{path}' has no Experimenter in the scene as saved: go back to the base and set it up there.");
        }

        /// <summary>Starts the experiment, its layouts made first (the scene is asked to go to its base, and to be saved).</summary>
        /// <param name="scenario">The place of the only scenario to run, or -1 for all of them.</param>
        internal static void Run(Experimenter experimenter, int scenario = -1)
            => AtItsBase(experimenter, "Making the experiment's layouts…", (e, models, warnings) => e.StartExperiments(models, scenario), scenario);

        /// <summary>Checks the experiment, its layouts made first; <paramref name="told"/> gets the problem (null when there is
        /// none) and what is worth knowing.</summary>
        internal static void Validate(Experimenter experimenter, Action<Experimenter, string, List<string>> told)
            => AtItsBase(experimenter, "Checking the experiment's layouts…", (e, models, warnings) =>
            {
                string problem = e.Validate(models, warnings);
                told(e, problem, warnings);
            });

        private static void AtItsBase(Experimenter experimenter, string doing, Action<Experimenter, Dictionary<string, SimulationConfig>, List<string>> work, int scenario = -1)
        {
            IReadOnlyList<string> Needed(Experimenter x) => scenario < 0 ? x.LayoutsRun : new[] { x.Scenarios[scenario].LayoutName };
            var warnings = new List<string>();
            // without layouts, or in Play (where they cannot be made: the experiment says so), nothing to prepare
            if (Needed(experimenter).All(l => l == Study.BaseLayout) || EditorApplication.isPlayingOrWillChangePlaymode)
            { work(experimenter, null, warnings); return; }
            string at = SimuLeanCommands.PathOf(experimenter.transform);
            bool selected = Selection.activeGameObject == experimenter.gameObject;
            LayoutActions.Later(doing, () =>
            {
                try
                {
                    if (!LayoutActions.AtTheBase()) return;
                    var e = At(at);
                    var (found, models) = ModelsFor(e, Needed(e), warnings);
                    foreach (string w in warnings) Debug.LogWarning("[Experimenter] " + w);
                    work(found, models, warnings);
                }
                finally
                {   // opening the scene again leaves nothing selected: its inspector shows the answer
                    if (selected && Selection.activeGameObject == null) Selection.activeGameObject = GameObject.Find(at);
                }
            });
        }

        /// <summary>Which of the layouts of a result set give another model now, a line each: every layout is made again.</summary>
        /// <param name="then">Layout and fingerprint, as the results keep them.</param>
        internal static List<string> ChangedSince(IEnumerable<(string layout, string fingerprint)> then, string root)
        {
            string path = SceneManager.GetActiveScene().path;
            var lines = new List<string>();
            foreach (var (layout, fingerprint) in then)
            {
                if (layout != Study.BaseLayout && LayoutFiles.Find(path, layout) == null) { lines.Add($"'{layout}' is not there any more."); continue; }
                if (string.IsNullOrEmpty(fingerprint)) { lines.Add($"'{layout}': these results did not keep which version of it they ran."); continue; }
                string now;
                try
                {
                    var model = layout == Study.BaseLayout ? ModelAt(root)
                                                           : Models(new[] { layout }, root, new List<string>())[layout];
                    now = ModelComparison.Fingerprint(model);
                }
                catch (ArgumentException e) { lines.Add($"'{layout}' cannot be made now: {e.Message}"); continue; }
                lines.Add(now == fingerprint ? $"'{layout}' is as it was." : $"'{layout}' has changed since: run it again to compare.");
            }
            return lines;
        }
    }
}
