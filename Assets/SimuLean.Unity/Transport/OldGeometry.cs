using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity
{
    /// <summary>
    /// The walk grids and travel matrices a model reads that were made before what they were made from changed
    /// (<see cref="UnityWalkGrid.OlderThanScene"/>, <see cref="UnityTravelMatrix.OlderThanScene"/>). A run uses them as they
    /// are, so the extracted model carries a sentence for each (<see cref="SimuLean.Serialization.SimulationConfig.Warnings"/>):
    /// its check, its runs and their saved results say it. Nothing is baked or filled here.
    /// </summary>
    public static class OldGeometry
    {
        /// <summary>A sentence for each one that the model of <paramref name="scene"/> reads; a grid that only an old matrix was
        /// filled from is in the matrix's. In Play, those of the scene as it was edited: Play draws and joins meshes of its
        /// own, which would make every grid look old. None in a built player, for the same reason.</summary>
        public static List<string> Of(Scene scene)
        {
#if UNITY_EDITOR
            return Application.isPlaying ? Kept(scene) : Look(scene);
#else
            return new List<string>();
#endif
        }

#if UNITY_EDITOR
        private const string PlayKey = "SimuLean.OldGeometry";

        [UnityEditor.InitializeOnLoadMethod]
        private static void Watch() => UnityEditor.EditorApplication.playModeStateChanged += change =>
        {
            if (change == UnityEditor.PlayModeStateChange.ExitingEditMode) KeepForPlay(SceneManager.GetActiveScene());
        };

        /// <summary>Keeps the sentences of <paramref name="scene"/> as it stands, for its Play (done as Play starts).</summary>
        public static void KeepForPlay(Scene scene) => UnityEditor.SessionState.SetString(PlayKey, scene.path + "\n" + string.Join("\n", Look(scene)));

        /// <summary>The sentences kept for the Play of <paramref name="scene"/>; none when they are of another one.</summary>
        public static List<string> Kept(Scene scene)
        {
            string kept = UnityEditor.SessionState.GetString(PlayKey, "");
            string start = scene.path + "\n";
            return kept.StartsWith(start, StringComparison.Ordinal)
                ? kept.Substring(start.Length).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList() : new List<string>();
        }
#endif

        private static List<string> Look(Scene scene)
        {
            var teams = UnityCompat.FindAll<UnityResourceTeam>().Where(t => t.gameObject.scene == scene).ToList();
            var walkers = UnityCompat.FindAll<SElement>().Where(e => e.gameObject.scene == scene && e.walkBy != null && e.walkBy.IsUsed).Select(e => e.walkBy).ToList();
            var grids = teams.Where(t => ExtractionRules.UsesWalkGrid(t.travel, t.physicsEstimate)).Select(t => t.walkGrid)
                             .Concat(walkers.Where(w => w.route == WalkRoute.Grid).Select(w => w.grid));
            var matrices = teams.Where(t => ExtractionRules.UsesMatrix(t.travel, t.physicsEstimate)).Select(t => t.matrix)
                                .Concat(walkers.Where(w => w.route == WalkRoute.Matrix).Select(w => w.matrix));
            return grids.Where(g => g != null).Distinct().OrderBy(g => g.name, StringComparer.Ordinal).Where(g => !g.NeedsBake && g.OlderThanScene()).Select(TextOf)
                        .Concat(matrices.Where(m => m != null).Distinct().OrderBy(m => m.name, StringComparer.Ordinal).Where(m => m.OlderThanScene()).Select(TextOf)).ToList();
        }

        public static string TextOf(UnityWalkGrid g)
            => $"Walk grid '{g.name}' was baked before something on its floor changed: who walks on it goes round where things stood, and to where they " +
               $"were — bake it again (simulean_invoke object='{g.name}' action=Bake).";

        public static string TextOf(UnityTravelMatrix m)
            => $"Travel matrix '{m.name}' was filled before {(m.Source == UnityTravelMatrix.FilledBy.Network ? "its nodes or tracks" : m.Source == UnityTravelMatrix.FilledBy.WalkGrid ? "its nodes or its walk grid" : "its nodes")} " +
               "changed: a run still uses the old distances — " +
               (m.Source == UnityTravelMatrix.FilledBy.WalkGrid && m.filledFromGrid != null && m.filledFromGrid.OlderThanScene()
                   ? $"bake '{m.filledFromGrid.name}', then fill it again." : "fill it again.");
    }
}
