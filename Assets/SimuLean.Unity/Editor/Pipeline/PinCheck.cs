using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Headless;
using SimuLean.Results.Live;
using SimuLean.Serialization;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>What a HUD pins and the model does not have: it shows nothing, and says so only while the model runs. Read-only.</summary>
    internal static class PinCheck
    {
        /// <summary>A sentence per pinned KPI or element that <paramref name="model"/> does not have.</summary>
        internal static IEnumerable<string> Problems(HudProfile profile, HeadlessModelFactory model)
        {
            foreach (string pin in profile.pinnedKpis)
                if (KpiDisplayCheck.Problem(pin, model) is string why) yield return "pin " + why;
            foreach (string e in profile.pinnedElements)
            {
                // the queues' panel pins a list by its name too
                if (model.Lists.Any(l => l.Key == e || l.Value.Name == e)) continue;
                int named = model.GetAllElements().Values.Distinct().Count(x => x.Name == e);
                if (named > 1) yield return $"pinned element '{e}': {named} elements have that name, and which one is not known. Give each its own name (simulean_rename).";
                else if (named == 0 && model.Find(e) == null) yield return $"pinned element '{e}': no such element or list.";
            }
        }

        /// <summary>The same for <c>simulean_validate</c>, of the HUDs of the scene (or under <paramref name="root"/>). The model is built only
        /// when one of them pins something.</summary>
        internal static IEnumerable<string> Warnings(GameObject root, SimulationConfig config)
        {
            var huds = UnityCompat.FindAll<SimHud>().Where(h => root != null ? h.transform.IsChildOf(root.transform) : h.gameObject.scene == SceneManager.GetActiveScene())
                                  .Where(h => h.profile != null && h.profile.pinnedKpis.Count + h.profile.pinnedElements.Count > 0).ToList();
            if (huds.Count == 0) return Enumerable.Empty<string>();
            var model = new HeadlessModelFactory(new SimClock(1));
            try { model.BuildModel(config); }
            catch (Exception) { return Enumerable.Empty<string>(); }   // an error of its own
            return huds.SelectMany(h => Problems(h.profile, model)).Distinct().Select(p => $"HUD: {p} Correct it or take it out with simulean_hud pins='…;…': pins= replaces them all, so give every one to keep, an element as element:<name>.").ToList();
        }
    }
}
