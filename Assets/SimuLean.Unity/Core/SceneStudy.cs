using System.Collections.Generic;
using SimuLean.Optimization;
using SimuLean.Results;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// A <see cref="Study"/> of the open scene: the scene extracted once (its clock's horizon,
    /// warm-up, calendar and end condition come with it), tables read with the Unity reader (CSV, <c>.data</c> and Excel),
    /// named after the scene. Scripts and the MCP build an experiment in one expression and run it headless, e.g.
    /// <code>SceneStudy.Of().Factor("Yard.capacity", 1, 2, 4).Factor("team:Crew.members[skill=welding]", 3, 5, 8)
    ///     .Factor("Plates.table", "Data/push.csv", "Data/pull.csv").Metric("makespan", "model.makespan")
    ///     .WithReplications(5).Run()</code>
    /// The scene is never changed.
    /// </summary>
    public static class SceneStudy
    {
        /// <param name="root">Model root (null = the scene's <see cref="UnityModelExtractor"/> root, else the whole scene).</param>
        /// <param name="progress">What makes the works go on from another progress than the scene's own (null = the scene's).</param>
        /// <param name="oneRun">It is run once, as in Play (<see cref="SceneExtractor.ExtractForRun"/>).</param>
        public static Study Of(GameObject root = null, System.Action<SimuLean.Serialization.SimulationConfig> progress = null, bool oneRun = false)
        {
            root = RootOf(root);
            var config = SceneExtractor.ExtractForRun(root, progress: progress, oneRun: oneRun).Config;
            var scene = root != null ? root.scene : UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            return new Study(config)
            {
                Name = $"Study_{scene.name}_{System.DateTime.Now:yyyyMMdd_HHmmss}",
                TableLoader = path => TableFiles.Read(path),
                ModelRoot = RootPath(root),
            }.AsLayout(OpenLayout.NameIn(scene));
        }

        /// <summary>The model of the study <see cref="Of"/> makes, to be looked at or compared and not run: without what a run says of
        /// the walk grids and matrices that are older than the scene (<see cref="SceneExtractor.ExtractForRun"/>).</summary>
        public static SimuLean.Serialization.SimulationConfig ModelOf(GameObject root = null) => SceneExtractor.Extract(RootOf(root)).Config;

        private static GameObject RootOf(GameObject root)
        {
            if (root != null) return root;
            var extractor = UnityCompat.FindAny<UnityModelExtractor>();
            return extractor != null ? extractor.modelRoot : null;
        }

        /// <summary>The path of a model root in its scene (<see cref="Study.WholeScene"/> without one).</summary>
        public static string RootPath(GameObject root)
        {
            if (root == null) return Study.WholeScene;
            string path = root.name;
            for (var t = root.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
            return path;
        }

        /// <summary>Runs <paramref name="study"/>, publishes the result set (the SimuLean window's Results tab) and writes it
        /// in <paramref name="formats"/> (none = no file). Main thread (reads the project folder).</summary>
        public static ResultSet RunAndPublish(Study study, ResultFormats formats = ResultFormats.None)
        {
            var set = ExternalRunner.Prepare().Run(study);   // outside the editor when the runner is there
            set.Model = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            foreach (string path in ResultsOutput.Keep(set, formats, ResultsOutput.ProjectRoot))
                Debug.Log($"[SimuLean] Results: {path}");
            return set;
        }
    }
}
