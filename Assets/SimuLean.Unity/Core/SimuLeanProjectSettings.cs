using System;
using System.Collections.Generic;
using System.IO;
using SimuLean.Results;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The project's SimuLean settings (<c>ProjectSettings/SimuLeanSettings.json</c>, shared through version control):
    /// scene set-up, the models folder, the project database and results (folder, confidence level, default export formats). Edited in the SimuLean window ▸
    /// Settings; read wherever needed (also at run time in the editor; a player reads it under
    /// <see cref="ResultsOutput.PlayerRoot"/> and, without the file, gets the defaults).
    /// </summary>
    [Serializable]
    public sealed class SimuLeanProjectSettings
    {
        public const string RelativePath = "ProjectSettings/SimuLeanSettings.json";

        // scene set-up (SimuLeanSceneSetup)
        public bool autoSetUpNewScenes = true;
        public bool initialSetUpDone;

        // models (SimuLeanModels): every model is a folder <modelsFolder>/<Name>/ with its scene <Name>.unity,
        // its model card (ModelCard.asset), its thumbnail and its own data
        [Tooltip("Folder of the project's models (one subfolder per model: its scene, model card and data), under Assets.")]
        public string modelsFolder = DefaultModelsFolder;
        public const string DefaultModelsFolder = "Assets/SimuLeanModels";

        // data: the project database every data table, timetable, pick list and export uses
        [Tooltip("The project database (SQLite): relative to the project, or absolute.")]
        public string databasePath = DefaultDatabase;
        public const string DefaultDatabase = "SimuLeanData/simulean.db";

        // results (ResultsOutput)
        [Tooltip("Folder of the exported results: relative to the project, or absolute.")]
        public string resultsFolder = "SimuLeanResults";
        [Tooltip("Confidence level of the intervals across replications.")]
        public double confidence = 0.95;
        [Tooltip("Formats of an export made by hand (the clock's run, the Results tab).")]
        public ResultFormats defaultFormats = ResultFormats.Excel;
        [Tooltip("Keep every experiment, study and optimisation (with all its candidates) in the project database — " +
                 "the Results tab lists them; delete them there. Off by default: results are kept only with a Save button.")]
        public bool storeResults = false;

        [Tooltip("Run experiments, studies and optimisations outside the editor, on .NET (the runner built in Library/SimuLeanRunner; " +
                 "about 10x faster per run). Off, or when there is no runner, they run in the editor as before.")]
        public bool runOutsideEditor = true;

        [Tooltip("When there is no runner, download the release's prebuilt one (once, about 35 MB, from the SimuLean " +
                 "repository on GitHub) into SimuLeanRunner/ — only while the project's engine is the release's own. Off: a .NET 10 " +
                 "SDK builds it, or the work runs in the editor.")]
        public bool downloadRunner = true;

        // the size a study, an experiment or a search may reach (SimuLean.Optimization.StudyLimits): refused above it before
        // anything is enumerated; raised on purpose
        [Tooltip("Scenarios a study or experiment may have (a full factorial multiplies its factors' levels): a larger one is " +
                 "refused before anything is enumerated. Default 10,000; raise it on purpose.")]
        public long maxStudyScenarios = SimuLean.Optimization.StudyLimits.DefaultMaxScenarios;
        [Tooltip("Runs (scenarios x replications; a search: candidates x replications) a study, experiment or search may make. " +
                 "Default 100,000; raise it on purpose.")]
        public long maxStudyRuns = SimuLean.Optimization.StudyLimits.DefaultMaxRuns;

        /// <summary>The sector packs shown in the SimuLean window (<see cref="SimuLeanPacks.CanHide"/>; core and the module
        /// packs are always shown).</summary>
        public List<string> shownPacks = new List<string>(SimuLeanPacks.DefaultShown);

        /// <summary>The Library also lists the visual-only presets (buildings, furniture, fences): off by default.</summary>
        public bool showVisuals = false;

        /// <summary>The settings file of the project at <paramref name="projectRoot"/> (defaults when missing or unreadable).</summary>
        public static SimuLeanProjectSettings Load(string projectRoot)
        {
            try
            {
                string path = Path.Combine(projectRoot, RelativePath);
                if (File.Exists(path)) return Sanitised(JsonUtility.FromJson<SimuLeanProjectSettings>(File.ReadAllText(path)));
            }
            catch { /* unreadable settings: defaults */ }
            return Sanitised(new SimuLeanProjectSettings());
        }

        /// <summary>The settings of this project (main thread: reads <see cref="Application.dataPath"/>).</summary>
        public static SimuLeanProjectSettings Load() => Load(ResultsOutput.ProjectRoot);

        public void Save(string projectRoot) => File.WriteAllText(Path.Combine(projectRoot, RelativePath), JsonUtility.ToJson(this, true));

        public void Save() => Save(ResultsOutput.ProjectRoot);

        private static SimuLeanProjectSettings Sanitised(SimuLeanProjectSettings s)
        {
            s = s ?? new SimuLeanProjectSettings();
            if (string.IsNullOrWhiteSpace(s.resultsFolder)) s.resultsFolder = "SimuLeanResults";
            if (string.IsNullOrWhiteSpace(s.modelsFolder)) s.modelsFolder = DefaultModelsFolder;   // also an older file
            s.modelsFolder = s.modelsFolder.Trim().Replace('\\', '/').TrimEnd('/');
            if (string.IsNullOrWhiteSpace(s.databasePath)) s.databasePath = DefaultDatabase;   // also an older file
            if (!(s.confidence > 0 && s.confidence < 1)) s.confidence = 0.95;   // also an older file without the field (0)
            if (s.shownPacks == null) s.shownPacks = new List<string>(SimuLeanPacks.DefaultShown);   // an older file
            s.shownPacks.RemoveAll(p => !SimuLeanPacks.CanHide(p));   // only a sector pack is a choice
            if (s.maxStudyScenarios <= 0) s.maxStudyScenarios = SimuLean.Optimization.StudyLimits.DefaultMaxScenarios;   // an older file
            if (s.maxStudyRuns <= 0) s.maxStudyRuns = SimuLean.Optimization.StudyLimits.DefaultMaxRuns;
            return s;
        }
    }
}
