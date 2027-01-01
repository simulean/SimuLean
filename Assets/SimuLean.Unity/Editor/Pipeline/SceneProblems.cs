using System.Collections.Generic;
using System.Linq;
using SimuLean.Serialization;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// What <c>simulean_validate</c> finds in the scene itself, beside the model extracted from it: places a walk grid does not
    /// reach, footprints one on another, carriers and belts that do not fit. The model alone does not show it (what a run should say travels with the model:
    /// <see cref="SimulationConfig.Warnings"/>), so
    /// each layout of a study is looked at while the scene shows it (<see cref="AddedTo"/>).
    /// </summary>
    internal sealed class SceneProblems
    {
        public readonly List<string> Errors = new List<string>(), Warnings = new List<string>(), Info = new List<string>();
        /// <summary>Each pair apart: a layout is compared with its base pair by pair, and told by cause.</summary>
        public readonly List<LayoutCheck.Problem> Overlaps = new List<LayoutCheck.Problem>();

        /// <param name="root">The model's root; null = the active scene.</param>
        /// <param name="model">The model extracted from it.</param>
        internal static SceneProblems Of(GameObject root, SimulationConfig model)
        {
            var scene = root != null ? root.scene : EditorSceneManager.GetActiveScene();
            var found = new SceneProblems();
            // the carrier views' settings (a park socket missing, park options without Park): the scene as edited
            found.Errors.AddRange(ItemCarrier.ProblemsIn(root));
            // a work place its team's walk grid cannot reach (a room behind a wall without a door)
            found.Errors.AddRange(WalkGridReach.ProblemsIn(root));
            found.Warnings.AddRange(Mobility.Problems(model));
            found.Warnings.AddRange(SceneIntegrity.Warnings(scene));
            found.Warnings.AddRange(LostReferences.Warnings(root, scene));
            found.Warnings.AddRange(ConveyorLayout.Warnings(root));
            found.Warnings.AddRange(ItemLookCheck.Warnings(root));
            found.Warnings.AddRange(PinCheck.Warnings(root, model));
            found.Overlaps.AddRange(LayoutCheck.Overlaps(LayoutCheck.Of(root, bodiesOnly: true)));
            found.Info.AddRange(PlacesCheck.Info(root));
            found.Info.AddRange(ConveyorLayout.RaisedLegs(root));
            return found;
        }

        /// <summary>What a layout shows and its base does not, with the layout's name. An overlap is a warning here: the base
        /// has the two apart, and the layout put them there.</summary>
        internal SceneProblems AddedTo(SceneProblems ofBase, string layout)
        {
            IEnumerable<string> New(List<string> now, List<string> before) => now.Except(before).Select(t => $"Layout '{layout}': {t}");
            var added = new SceneProblems();
            added.Errors.AddRange(New(Errors, ofBase.Errors));
            added.Warnings.AddRange(New(Warnings, ofBase.Warnings));
            var known = new HashSet<string>(ofBase.Overlaps.Select(o => o.Text));
            added.Warnings.AddRange(New(ModelLayout.OverlapsByCause(Overlaps.Where(o => !known.Contains(o.Text))), new List<string>()));
            added.Info.AddRange(New(Info, ofBase.Info));
            return added;
        }

        internal void Add(SceneProblems more)
        {
            Errors.AddRange(more.Errors);
            Warnings.AddRange(more.Warnings);
            Overlaps.AddRange(more.Overlaps);
            Info.AddRange(more.Info);
        }
    }
}
