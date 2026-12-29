using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The edits of one <c>simulean_apply</c>. What a single <c>simulean_set</c> does at once after its edit — rebuild a
    /// rack's lanes, check a rule parameter list, check the labels an expression reads — waits for the end of the list: a
    /// later operation may set another layout field, the rule or the label. Passed to each edit it covers; an edit without
    /// one (a plain <c>simulean_set</c>) does its follow-ups at once.
    /// </summary>
    internal sealed class EditSession
    {
        private readonly HashSet<UnityStorageRack> racks = new HashSet<UnityStorageRack>();
        private readonly HashSet<Component> ruleChecks = new HashSet<Component>();
        private readonly List<string> edited = new List<string>();

        /// <summary>The rack's lanes are rebuilt once, after the last edit (when the list is kept).</summary>
        public void RebuildLater(UnityStorageRack rack) => racks.Add(rack);

        private readonly HashSet<SimuLean.Unity.Naval.UnityPanelLine> panelLines = new HashSet<SimuLean.Unity.Naval.UnityPanelLine>();

        /// <summary>The panel line's stations are made once, after the last edit.</summary>
        public void RebuildLater(SimuLean.Unity.Naval.UnityPanelLine line) => panelLines.Add(line);

        /// <summary>The panel lines whose data changed (still in the scene).</summary>
        public List<SimuLean.Unity.Naval.UnityPanelLine> PanelLinesToRebuild => panelLines.Where(l => l != null).ToList();

        /// <summary>True when the rack waits for a rebuild, which no longer waits: a <c>lanes[...]</c> set further on in the
        /// list needs the lanes of the layout set before it, so the caller rebuilds them at once.</summary>
        public bool TakeRebuild(UnityStorageRack rack) => rack != null && racks.Remove(rack);

        private readonly Dictionary<Component, Action> drawLater = new Dictionary<Component, Action>();
        private readonly Dictionary<Component, Action> redrawIfUndone = new Dictionary<Component, Action>();

        /// <summary>The component's view is drawn once, after the last edit, when the list is kept: undoing the edits gives
        /// the fields back, not what was drawn from them.</summary>
        public void DrawLater(Component component, Action draw) => drawLater[component] = draw;

        /// <summary>The component was drawn at once, for the edits after it: drawn again when the list is undone.</summary>
        public void RedrawIfUndone(Component component, Action draw) => redrawIfUndone[component] = draw;

        /// <summary>Draws what waited (the list is kept), and answers the names of the objects drawn.</summary>
        public List<string> DrawKept() => Draw(drawLater);

        /// <summary>Draws again what an undone list had drawn, from the fields as they were.</summary>
        public void DrawUndone() => Draw(redrawIfUndone);

        private static List<string> Draw(Dictionary<Component, Action> views)
        {
            var drawn = new List<string>();
            foreach (var kv in views)
                if (kv.Key != null) { kv.Value(); drawn.Add(kv.Key.name); }   // removed further on in the list, or never kept
            return drawn;
        }

        private readonly List<(GameObject owner, Func<string> problem)> readChecks = new List<(GameObject, Func<string>)>();

        /// <summary>An expression that names an element the scene does not have: checked again after the last edit, since a
        /// later one may make it.</summary>
        public void CheckReadsLater(GameObject owner, Func<string> problem) => readChecks.Add((owner, problem));

        /// <summary>What the expressions still name and the scene does not have (null objects: removed further on).</summary>
        public List<string> ReadWarnings() => readChecks.Where(c => c.owner != null).Select(c => c.problem()).Where(p => p != null).Distinct().ToList();

        /// <summary>The objects renamed, each with the names it drew random numbers by before its first renaming: what another name
        /// changes is said once, for all of them.</summary>
        public readonly Dictionary<GameObject, HashSet<string>> Renamed = new Dictionary<GameObject, HashSet<string>>();

        /// <summary>What to say of the copies that joined their original's downtimes, asked after the last edit: a later one may rename
        /// a copy or take it out (then null).</summary>
        public readonly List<Func<string>> Joined = new List<Func<string>>();

        /// <summary>What to say of a removed or renamed object, asked after the last edit: a later one may put another in its place, or
        /// correct what named it.</summary>
        public readonly List<Func<IEnumerable<string>>> Later = new List<Func<IEnumerable<string>>>();

        /// <summary>The component's rule parameter lists are checked once, after the last edit.</summary>
        public void CheckRulesLater(Component component) => ruleChecks.Add(component);

        /// <summary>An object a <c>set</c> operation changed: its unset label reads are checked after the last edit.</summary>
        public void Edited(string objectName) => edited.Add(objectName);

        /// <summary>The racks whose layout changed (still in the scene), in the order first edited.</summary>
        public List<UnityStorageRack> RacksToRebuild => racks.Where(r => r != null).ToList();

        /// <summary>The objects the <c>set</c> operations changed, each once, in the order first edited.</summary>
        public List<string> EditedObjects => edited.Distinct().ToList();

        /// <summary>The problems of the rule parameter lists edited (components still in the scene).</summary>
        public List<string> RuleWarnings()
        {
            var w = new List<string>();
            foreach (var c in ruleChecks) if (c != null) w.AddRange(RuleParameterChecks.Problems(c));
            return w;
        }
    }
}
