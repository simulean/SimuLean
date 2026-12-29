using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Stations that serve more people at once than their model has places: the run is right, and the ones beyond are drawn standing in
    /// front (<see cref="ServiceRule"/>). A queue is not looked at: who does not find a seat waits standing. Read-only.
    /// </summary>
    internal static class PlacesCheck
    {
        internal static IEnumerable<string> Info(GameObject root)
        {
            var over = new List<string>();
            foreach (var e in UnityCompat.FindAll<SElement>().Where(e => root != null ? e.transform.IsChildOf(root.transform) : e.gameObject.scene == SceneManager.GetActiveScene())
                                         .OrderBy(e => e.name, System.StringComparer.Ordinal))
            {
                int atOnce = !ServiceRule.DrawsItemsOf(e) ? 0 : e is UnityMultiServer station ? station.capacity : e is UnityDelay delay ? delay.capacity : 0;
                if (atOnce < 2) continue;
                var places = ServiceRule.Of(e).Units;
                if (places.Count > 0 && places.Count < atOnce && places.Any(p => !p.CarrierSpot)) over.Add($"'{e.name}' {atOnce} on {places.Count}");
            }
            if (over.Count == 0) yield break;
            yield return $"more people at once than the model has places: {string.Join(", ", over.Take(5))}{(over.Count > 5 ? $" and {over.Count - 5} more" : "")}. The run is right; the ones beyond " +
                         "are drawn standing in front. simulean_repeat makes a station of each place (capacity 1 each), or show a model with more places.";
        }
    }
}
